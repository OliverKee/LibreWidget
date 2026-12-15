// Runs the Scriptable script under Node with stand-ins for Scriptable's API: node --test ios/tests
const test = require("node:test");
const assert = require("node:assert");
const crypto = require("node:crypto");
const fs = require("node:fs");
const path = require("node:path");

const source = fs.readFileSync(path.join(__dirname, "..", "LibreWidget.js"), "utf8");
const AsyncFunction = Object.getPrototypeOf(async function () {}).constructor;

/** Records every call, so a test can read back what a widget would show. */
function recorder(kind, log) {
  const node = { kind, children: [] };
  return new Proxy(node, {
    get(target, name) {
      if (name in target) return target[name];
      if (typeof name !== "string") return undefined;
      if (/^(add|present|layout|center|bottom|top|apply|set|fill|stroke|move|get)/.test(name)) {
        return (...a) => {
          if (name === "addText") log.push(a[0]);
          const child = recorder(name, log);
          target.children.push(child);
          return child;
        };
      }
      return undefined;
    },
    set(target, name, value) { target[name] = value; return true; },
  });
}

/** Loads the script with fresh stand-ins; `server(request)` answers its HTTP calls with [status, body]. */
async function load(server = () => { throw new Error("offline"); }) {
  const keychain = new Map();
  const files = new Map();
  const texts = [];
  const requests = [];
  class Request {
    constructor(url) { this.url = url; this.method = "GET"; }
    async loadString() {
      requests.push({ url: this.url, method: this.method, headers: this.headers, body: this.body && JSON.parse(this.body) });
      const [statusCode, body] = server(requests[requests.length - 1]);
      this.response = { statusCode };
      return typeof body === "string" ? body : JSON.stringify(body);
    }
  }
  const plain = (name) => class { constructor(...a) { this.name = name; this.args = a; return recorder(name, texts); } };
  const globals = {
    Request,
    Keychain: { contains: (k) => keychain.has(k), get: (k) => keychain.get(k), set: (k, v) => keychain.set(k, v), remove: (k) => keychain.delete(k) },
    FileManager: { local: () => ({ cacheDirectory: () => "/cache", joinPath: (a, b) => a + "/" + b, fileExists: (p) => files.has(p),
      readString: (p) => files.get(p), writeString: (p, v) => files.set(p, v), remove: (p) => files.delete(p) }) },
    ListWidget: plain("ListWidget"), DrawContext: plain("DrawContext"), Path: plain("Path"), Alert: plain("Alert"),
    Color: class { constructor(hex, alpha) { this.hex = hex; this.alpha = alpha; } },
    Size: class { constructor(w, h) { this.width = w; this.height = h; } },
    Point: class { constructor(x, y) { assert.ok(Number.isFinite(x) && Number.isFinite(y), "chart point off the canvas"); } },
    Rect: class { constructor(...a) { assert.ok(a.every(Number.isFinite), "chart rectangle off the canvas"); } },
    Font: new Proxy({}, { get: () => (size) => ({ size }) }),
    Script: { setWidget() {}, complete() {} },
    config: {}, args: {},
    __libreWidgetTest: {},
  };
  await new AsyncFunction(...Object.keys(globals), source)(...Object.values(globals));
  return { api: globals.__libreWidgetTest, keychain, files, texts, requests };
}

const stamp = (ms) => {
  const d = new Date(ms);
  const h = d.getUTCHours();
  return `${d.getUTCMonth() + 1}/${d.getUTCDate()}/${d.getUTCFullYear()} ${h % 12 || 12}:${String(d.getUTCMinutes()).padStart(2, "0")}:${String(d.getUTCSeconds()).padStart(2, "0")} ${h < 12 ? "AM" : "PM"}`;
};
const NOW = Date.UTC(2026, 11, 15, 12, 30, 0);
const point = (minutesAgo, value, arrow) => ({ FactoryTimestamp: stamp(NOW - minutesAgo * 60000), GlucoseUnits: 0, Value: value, ValueInMgPerDl: value * 18, TrendArrow: arrow });

/** A LibreLinkUp that first asks for a newer client, then sends the account to its region. */
function fakeLibreLinkUp(state = {}) {
  return (request) => {
    const url = new URL(request.url);
    if (url.pathname === "/llu/auth/login") {
      state.logins = (state.logins || 0) + 1;
      if (request.body.password !== "secret") return [200, { status: 2, error: { message: "notAuthenticated" } }];
      if (request.headers.version === "4.16.0") return [403, { status: 920, data: { minimumVersion: "4.17.0" } }];
      if (url.host === "api-eu.libreview.io") return [200, { status: 0, data: { redirect: true, region: "DE" } }];
      state.token = "token-" + state.logins;
      return [200, { status: 0, data: { user: { id: "user-1" }, authTicket: { token: state.token, expires: (NOW + 3600000) / 1000 } } }];
    }
    if (request.headers.authorization !== "Bearer " + state.token) return [401, ""];
    assert.strictEqual(request.headers["account-id"], crypto.createHash("sha256").update("user-1").digest("hex"));
    assert.strictEqual(url.host, "api-de.libreview.io");
    if (url.pathname === "/llu/connections") return [200, { status: 0, data: [{ patientId: "patient 1", firstName: "A", lastName: "B" }] }];
    if (url.pathname === "/llu/connections/patient%201/graph") {
      return [200, { status: 0, data: {
        connection: { glucoseMeasurement: point(1, 6.8, 3), sensor: { a: (NOW - 5 * 86400000) / 1000 } },
        graphData: [point(16, 6.6), point(31, 7.1), point(46, 10.4)],
      } }];
    }
    return [404, "not found"];
  };
}

test("sha256Hex matches a real SHA-256", async () => {
  const { api } = await load();
  for (const text of ["", "abc", "user-1", "9f8b1c1e-2d3a-11ee-be56-0242ac120002", "x".repeat(55), "x".repeat(56), "x".repeat(200), "žltý kôň"]) {
    assert.strictEqual(api.sha256Hex(text), crypto.createHash("sha256").update(text).digest("hex"), text);
  }
});

test("readings are parsed like the Windows client does", async () => {
  const { api } = await load();
  assert.strictEqual(api.parseTimestamp("12/15/2026 12:05:09 AM"), Date.UTC(2026, 11, 15, 0, 5, 9));
  assert.strictEqual(api.parseTimestamp("1/2/2026 12:00:00 PM"), Date.UTC(2026, 0, 2, 12, 0, 0));
  assert.strictEqual(api.parseTimestamp("1/2/2026 3:04:05 PM"), Date.UTC(2026, 0, 2, 15, 4, 5));
  assert.deepStrictEqual(api.parseReading({ FactoryTimestamp: "1/2/2026 3:04:05 PM", GlucoseUnits: 1, Value: 126, ValueInMgPerDl: 126, TrendArrow: 4 }),
    { time: Date.UTC(2026, 0, 2, 15, 4, 5), mmol: 7, trend: 4 });
  assert.strictEqual(api.parseReading({ FactoryTimestamp: "nonsense", GlucoseUnits: 0, Value: 5 }), null);
  assert.strictEqual(api.parseReading({ FactoryTimestamp: "1/2/2026 3:04:05 PM", GlucoseUnits: 0, Value: 0 }), null);
});

test("state, delta and age follow the Windows rules", async () => {
  const { api } = await load();
  assert.deepStrictEqual([3.8, 3.9, 10.0, 10.1].map(api.classify), ["low", "inRange", "inRange", "high"]);
  const history = [{ time: NOW - 16 * 60000, mmol: 6.6 }, { time: NOW - 31 * 60000, mmol: 7.1 }];
  assert.strictEqual(api.computeDelta({ time: NOW - 60000, mmol: 6.8 }, history), 0.2);
  assert.strictEqual(api.computeDelta({ time: NOW + 10 * 60000, mmol: 6.8 }, history), null);
  assert.deepStrictEqual([null, -0.5, 0.2, 0].map(api.formatDelta), ["", "−0.5", "+0.2", "0.0"]);
  assert.strictEqual(api.sensorDaysLeft(NOW - 5 * 86400000, NOW), 9);
  assert.strictEqual(api.sensorDaysLeft(NOW - 20 * 86400000, NOW), 0);
  const old = api.describe({ current: { time: NOW - 16 * 60000, mmol: 3.5, trend: 2 }, history: [] }, NOW);
  assert.deepStrictEqual([old.status, old.color, old.arrow], ["OUT OF DATE", api.PALETTE.grey, ""]);
});

test("signs in through version and region answers, then reuses the session", async () => {
  const state = {};
  const { api, keychain, texts, requests } = await load(fakeLibreLinkUp(state));
  await api.signIn("me@example.com", "secret");
  assert.strictEqual(state.logins, 3);
  await api.loadWidget("small", null, NOW);
  assert.strictEqual(state.logins, 3, "a refresh must not sign in again");
  assert.ok(texts.includes("6.8") && texts.includes("→") && texts.includes("+0.2 mmol/l") && texts.includes("IN RANGE"), texts.join("|"));
  assert.ok(requests.every((r) => r.headers.product === "llu.android" && r.headers["user-agent"]));
  assert.strictEqual(JSON.parse(keychain.get("librewidget.session")).version, "4.17.0");
});

test("signs in again when the server no longer accepts the session", async () => {
  const state = {};
  const { api } = await load(fakeLibreLinkUp(state));
  await api.signIn("me@example.com", "secret");
  state.token = "revoked";
  const snapshot = await api.fetchSnapshot(NOW);
  assert.strictEqual(snapshot.current.mmol, 6.8);
  assert.strictEqual(state.logins, 6);
});

test("a wrong password is forgotten instead of being retried on every refresh", async () => {
  const state = {};
  const { api, keychain, texts } = await load(fakeLibreLinkUp(state));
  keychain.set("librewidget.credentials", JSON.stringify({ email: "me@example.com", password: "wrong" }));
  await api.loadWidget("small", null, NOW);
  assert.ok(texts.includes("Wrong e-mail or password."));
  await api.loadWidget("small", null, NOW);
  assert.strictEqual(state.logins, 1);
  assert.ok(texts.some((t) => t.startsWith("Open Scriptable")));
});

test("offline, the last reading is shown with its time and greys out once old", async () => {
  let online = true;
  const live = fakeLibreLinkUp();
  const { api, texts } = await load((r) => { if (!online) throw new Error("offline"); return live(r); });
  await api.signIn("me@example.com", "secret");
  await api.loadWidget("medium", null, NOW);
  online = false;
  texts.length = 0;
  await api.loadWidget("small", null, NOW + 5 * 60000);
  assert.ok(texts.includes("6.8") && texts.includes("IN RANGE"), texts.join("|"));
  texts.length = 0;
  await api.loadWidget("small", null, NOW + 30 * 60000);
  assert.ok(texts.includes("6.8") && texts.includes("OUT OF DATE") && !texts.includes("→"), texts.join("|"));
});

test("every widget size renders the sample data", async () => {
  const { api, texts } = await load();
  for (const family of ["small", "medium", "large", "accessoryCircular", "accessoryRectangular", "accessoryInline"]) {
    for (const [kind, value] of [["normal", "6.8"], ["low", "3.5"], ["high", "14.2"]]) {
      texts.length = 0;
      await api.loadWidget(family, "demo " + kind, NOW);
      assert.ok(texts.some((t) => t.startsWith(value) || t.startsWith("| " + value.replace(".", ","))), family + " " + kind + ": " + texts.join("|"));
    }
  }
});

test("the reading next to the date is set apart from it and shows its time only when old", async () => {
  const { api, texts } = await load();
  await api.loadWidget("accessoryInline", "demo normal", NOW);
  assert.deepStrictEqual(texts, ["| 6,8 mmol/l →"]);
  texts.length = 0;
  api.buildWidget("accessoryInline", { current: { time: NOW - 30 * 60000, mmol: 7.7, trend: 3 }, history: [] }, NOW, true);
  assert.match(texts[0], /^\| 7,7 mmol\/l \(\d\d:\d\d\)$/);
});
