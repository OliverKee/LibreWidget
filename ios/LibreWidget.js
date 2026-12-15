// Variables used by Scriptable.
// These must be at the very top of the file. Do not edit.
// icon-color: deep-green; icon-glyph: tint;

// LibreWidget for iPhone: the current glucose from LibreLinkUp as a home screen or lock screen widget.
// Runs in the Scriptable app. Not a medical device; see ios/README.md.

const CLIENT_VERSION = "4.16.0"; // Abbott rejects clients it considers too old; the script follows the version it asks for.
const DEFAULT_BASE_URL = "https://api-eu.libreview.io";
const LOW = 3.9;
const HIGH = 10.0;
const STALE_AFTER_MS = 15 * 60 * 1000;
const MAX_DELTA_GAP_MS = 20 * 60 * 1000;
const SENSOR_LIFETIME_DAYS = 14;
const REFRESH_AFTER_MS = 5 * 60 * 1000; // a wish; iOS decides when a widget is really refreshed

const KEY_CREDENTIALS = "librewidget.credentials";
const KEY_SESSION = "librewidget.session";
const CACHE_FILE = "librewidget-snapshot.json";

const PALETTE = {
  green: "#4ADE80",
  red: "#FB7185",
  yellow: "#FBBF24",
  grey: "#64748B",
  muted: "#94A3B8",
  label: "#CBD5E1",
  text: "#F8FAFC",
  card: "#1E293B",
  track: "#334155",
};

// ---------- glucose logic (mirrors GlucoseStats.cs and GlucoseFormat.cs) ----------

function classify(mmol) {
  return mmol < LOW ? "low" : mmol > HIGH ? "high" : "inRange";
}

function isStale(reading, now) {
  return !reading || now - reading.time > STALE_AFTER_MS;
}

function formatValue(mmol) {
  return mmol.toFixed(1);
}

function formatArrow(trend) {
  return { 1: "↓", 2: "↘", 3: "→", 4: "↗", 5: "↑" }[trend] || "";
}

function computeDelta(current, history) {
  let previous = null;
  for (const r of history) {
    if (r.time < current.time && (!previous || r.time > previous.time)) previous = r;
  }
  if (!previous || current.time - previous.time > MAX_DELTA_GAP_MS) return null;
  return Math.round((current.mmol - previous.mmol) * 10) / 10;
}

function formatDelta(delta) {
  if (delta === null || delta === undefined) return "";
  if (delta < 0) return "−" + formatValue(-delta);
  if (delta > 0) return "+" + formatValue(delta);
  return formatValue(0);
}

function formatClock(time) {
  const d = new Date(time);
  return String(d.getHours()).padStart(2, "0") + ":" + String(d.getMinutes()).padStart(2, "0");
}

function sharePercent(readings, state) {
  if (readings.length === 0) return null;
  return Math.round((100 * readings.filter((r) => classify(r.mmol) === state).length) / readings.length);
}

function average(readings) {
  if (readings.length === 0) return null;
  return Math.round((readings.reduce((sum, r) => sum + r.mmol, 0) / readings.length) * 10) / 10;
}

function sensorDaysLeft(activatedAt, now) {
  if (!activatedAt) return null;
  const left = (activatedAt + SENSOR_LIFETIME_DAYS * 86400000 - now) / 86400000;
  return Math.min(SENSOR_LIFETIME_DAYS, Math.max(0, Math.ceil(left)));
}

/** Everything the widget prints for a snapshot, as plain texts and a colour. */
function describe(snapshot, now) {
  const current = snapshot.current;
  if (!current) {
    return { value: "--", arrow: "", delta: "", status: "NO READING", clock: "", color: PALETTE.grey, stale: true };
  }
  const stale = isStale(current, now);
  const state = classify(current.mmol);
  return {
    value: formatValue(current.mmol),
    arrow: stale ? "" : formatArrow(current.trend),
    delta: stale ? "" : formatDelta(computeDelta(current, snapshot.history)),
    status: stale ? "OUT OF DATE" : state === "low" ? "LOW GLUCOSE" : state === "high" ? "HIGH GLUCOSE" : "IN RANGE",
    clock: formatClock(current.time),
    color: stale ? PALETTE.grey : state === "low" ? PALETTE.red : state === "high" ? PALETTE.yellow : PALETTE.green,
    stale,
  };
}

// ---------- LibreLinkUp client (port of LibreLinkUpClient.cs) ----------

class LluError extends Error {
  constructor(kind, message) {
    super(message);
    this.kind = kind; // invalidCredentials | actionRequired | rateLimited | unauthorized | unexpected | network | notSignedIn
  }
}

async function send(session, method, path, body) {
  const request = new Request(session.baseUrl + path);
  request.method = method;
  request.timeoutInterval = 15;
  const headers = {
    product: "llu.android",
    version: session.version,
    "cache-control": "no-cache",
    accept: "application/json",
    "user-agent": "Mozilla/5.0", // the servers turn away requests without one
  };
  if (session.token) headers.authorization = "Bearer " + session.token;
  if (session.accountIdHash) headers["account-id"] = session.accountIdHash;
  if (body) {
    headers["content-type"] = "application/json";
    request.body = JSON.stringify(body);
  }
  request.headers = headers;

  let text;
  try {
    text = await request.loadString();
  } catch (e) {
    throw new LluError("network", "LibreLinkUp cannot be reached.");
  }
  const code = request.response ? request.response.statusCode : 200;
  if (code === 429) throw new LluError("rateLimited", "Too many requests; try again later.");
  if (code === 401) throw new LluError("unauthorized", "The session expired; sign in again.");

  let json = null;
  try {
    json = JSON.parse(text);
  } catch (e) {
    if (code >= 200 && code < 300) throw new LluError("unexpected", "LibreLinkUp sent an unreadable answer.");
  }
  // The API also explains some refusals (such as a client version that is too old) in an error response.
  if ((code < 200 || code >= 300) && (!json || json.status === undefined)) {
    throw new LluError("network", "LibreLinkUp answered with HTTP " + code + ".");
  }
  return json;
}

async function login(email, password) {
  const session = { baseUrl: DEFAULT_BASE_URL, version: CLIENT_VERSION };
  // The first answers may only name the regional server of the account, or a newer client version to claim.
  for (let attempt = 0; attempt < 4; attempt++) {
    const answer = await send(session, "POST", "/llu/auth/login", { email, password });
    const data = (answer && answer.data) || {};
    const status = answer ? answer.status : undefined;

    if (status === 920 && data.minimumVersion && data.minimumVersion !== session.version) {
      session.version = data.minimumVersion;
      continue;
    }
    if (data.redirect === true && data.region) {
      session.baseUrl = "https://api-" + String(data.region).toLowerCase() + ".libreview.io";
      continue;
    }
    if (data.step && data.step.type) {
      throw new LluError("actionRequired", "The account needs attention in the LibreLinkUp app first (" + data.step.type + ").");
    }
    if (status === 2) throw new LluError("invalidCredentials", "Wrong e-mail or password.");

    const token = data.authTicket && data.authTicket.token;
    const userId = data.user && data.user.id;
    if (!token || !userId) {
      const detail = (answer && answer.error && answer.error.message) || "status " + status;
      throw new LluError("unexpected", "LibreLinkUp refused the sign-in: " + detail);
    }
    session.token = token;
    session.expires = (data.authTicket.expires || 0) * 1000;
    session.accountIdHash = sha256Hex(userId);
    return session;
  }
  throw new LluError("unexpected", "LibreLinkUp kept redirecting to another region.");
}

async function sendAuthorized(session, path) {
  const answer = await send(session, "GET", path, null);
  if (!answer || answer.status !== 0) {
    const detail = (answer && answer.error && answer.error.message) || "status " + (answer && answer.status);
    throw new LluError("unexpected", "LibreLinkUp refused the request: " + detail);
  }
  return answer;
}

async function firstPatientId(session) {
  const answer = await sendAuthorized(session, "/llu/connections");
  const first = (Array.isArray(answer.data) ? answer.data : []).find((c) => c && c.patientId);
  if (!first) throw new LluError("actionRequired", "Nobody shares a sensor with this LibreLinkUp account yet.");
  return first.patientId;
}

function parseTimestamp(text) {
  // "M/d/yyyy h:mm:ss tt", in UTC
  const m = /^(\d{1,2})\/(\d{1,2})\/(\d{4}) (\d{1,2}):(\d{2}):(\d{2}) (AM|PM)$/.exec(text || "");
  if (!m) return null;
  let hour = Number(m[4]) % 12;
  if (m[7] === "PM") hour += 12;
  return Date.UTC(Number(m[3]), Number(m[1]) - 1, Number(m[2]), hour, Number(m[5]), Number(m[6]));
}

function parseReading(item) {
  if (!item || typeof item !== "object") return null;
  const time = parseTimestamp(item.FactoryTimestamp);
  if (time === null) return null;
  // "Value" is in the unit the account uses; fall back to the mg/dL field for mg/dL accounts.
  let mmol = null;
  if (item.GlucoseUnits === 0 && typeof item.Value === "number") mmol = item.Value;
  else if (item.GlucoseUnits !== 0 && typeof item.ValueInMgPerDl === "number") mmol = Math.round((item.ValueInMgPerDl / 18) * 10) / 10;
  if (mmol === null || !(mmol > 0)) return null;
  const arrow = Number(item.TrendArrow) || 0;
  return { time, mmol, trend: arrow >= 1 && arrow <= 5 ? arrow : 0 };
}

async function getSnapshot(session) {
  const answer = await sendAuthorized(session, "/llu/connections/" + encodeURIComponent(session.patientId) + "/graph");
  const data = answer.data || {};
  const connection = data.connection || {};
  const history = (Array.isArray(data.graphData) ? data.graphData : []).map(parseReading).filter(Boolean);
  history.sort((a, b) => a.time - b.time);
  const activated = connection.sensor && Number(connection.sensor.a);
  return {
    current: parseReading(connection.glucoseMeasurement),
    history,
    sensorActivatedAt: activated > 0 ? activated * 1000 : null,
  };
}

// ---------- storage ----------

function readKeychainJson(key) {
  if (!Keychain.contains(key)) return null;
  try {
    return JSON.parse(Keychain.get(key));
  } catch (e) {
    return null;
  }
}

function forget(key) {
  if (Keychain.contains(key)) Keychain.remove(key);
}

async function signIn(email, password) {
  const session = await login(email, password);
  session.patientId = await firstPatientId(session);
  Keychain.set(KEY_CREDENTIALS, JSON.stringify({ email, password }));
  Keychain.set(KEY_SESSION, JSON.stringify(session));
  return session;
}

function signOut() {
  forget(KEY_CREDENTIALS);
  forget(KEY_SESSION);
  const fm = FileManager.local();
  const path = fm.joinPath(fm.cacheDirectory(), CACHE_FILE);
  if (fm.fileExists(path)) fm.remove(path);
}

/** The latest snapshot, signing in again only when the saved session no longer works. */
async function fetchSnapshot(now) {
  const credentials = readKeychainJson(KEY_CREDENTIALS);
  if (!credentials) throw new LluError("notSignedIn", "Open Scriptable and run LibreWidget to sign in.");

  let session = readKeychainJson(KEY_SESSION);
  const usable = session && session.token && session.patientId && (!session.expires || session.expires > now + 60000);
  try {
    if (!usable) session = await signIn(credentials.email, credentials.password);
    try {
      return await getSnapshot(session);
    } catch (e) {
      if (!(e instanceof LluError) || e.kind !== "unauthorized" || !usable) throw e;
      session = await signIn(credentials.email, credentials.password);
      return await getSnapshot(session);
    }
  } catch (e) {
    // A wrong password must not be tried again on every refresh; that gets the account locked.
    if (e instanceof LluError && e.kind === "invalidCredentials") signOut();
    throw e;
  }
}

function saveCache(snapshot) {
  const fm = FileManager.local();
  fm.writeString(fm.joinPath(fm.cacheDirectory(), CACHE_FILE), JSON.stringify(snapshot));
}

function loadCache() {
  const fm = FileManager.local();
  const path = fm.joinPath(fm.cacheDirectory(), CACHE_FILE);
  if (!fm.fileExists(path)) return null;
  try {
    return JSON.parse(fm.readString(path));
  } catch (e) {
    return null;
  }
}

// ---------- SHA-256 (Scriptable has none built in; the API wants the hashed user id) ----------

function sha256Hex(text) {
  const bytes = [];
  for (const ch of unescape(encodeURIComponent(text))) bytes.push(ch.charCodeAt(0));
  const bitLength = bytes.length * 8;
  bytes.push(0x80);
  while (bytes.length % 64 !== 56) bytes.push(0);
  for (let shift = 56; shift >= 0; shift -= 8) bytes.push(shift >= 32 ? (Math.floor(bitLength / 4294967296) >>> (shift - 32)) & 255 : (bitLength >>> shift) & 255);

  const k = [];
  for (let n = 2; k.length < 64; n++) {
    let prime = true;
    for (let d = 2; d * d <= n; d++) if (n % d === 0) prime = false;
    if (prime) k.push(Math.floor((Math.cbrt(n) % 1) * 4294967296));
  }
  const h = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
  const rotr = (x, n) => (x >>> n) | (x << (32 - n));

  for (let offset = 0; offset < bytes.length; offset += 64) {
    const w = [];
    for (let i = 0; i < 16; i++) {
      w[i] = ((bytes[offset + 4 * i] << 24) | (bytes[offset + 4 * i + 1] << 16) | (bytes[offset + 4 * i + 2] << 8) | bytes[offset + 4 * i + 3]) >>> 0;
    }
    for (let i = 16; i < 64; i++) {
      const s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
      const s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
      w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
    }
    let [a, b, c, d, e, f, g, hh] = h;
    for (let i = 0; i < 64; i++) {
      const t1 = (hh + (rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25)) + ((e & f) ^ (~e & g)) + k[i] + w[i]) >>> 0;
      const t2 = ((rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22)) + ((a & b) ^ (a & c) ^ (b & c))) >>> 0;
      hh = g; g = f; f = e; e = (d + t1) >>> 0; d = c; c = b; b = a; a = (t1 + t2) >>> 0;
    }
    [a, b, c, d, e, f, g, hh].forEach((v, i) => { h[i] = (h[i] + v) >>> 0; });
  }
  return h.map((v) => v.toString(16).padStart(8, "0")).join("");
}

// ---------- sample data (widget parameter "demo normal", "demo low" or "demo high") ----------

function demoSnapshot(kind, now) {
  const [end, trend] = kind === "low" ? [3.5, 2] : kind === "high" ? [14.2, 5] : [6.8, 3];
  const history = [];
  for (let i = 48; i >= 1; i--) {
    const wave = 1.6 * Math.sin(i / 5) + 0.7 * Math.sin(i / 2.3);
    const pull = Math.max(0, 1 - i / 10); // the last hours lead to the final value
    const mmol = Math.round(((6.6 + wave) * (1 - pull) + end * pull) * 10) / 10;
    history.push({ time: now - i * 15 * 60000, mmol, trend: 0 });
  }
  return { current: { time: now - 60000, mmol: end, trend }, history, sensorActivatedAt: now - 5 * 86400000 };
}

// ---------- drawing ----------

function drawChart(snapshot, now, hours, width, height, lineColor) {
  const from = now - hours * 3600000;
  const points = snapshot.history.filter((r) => r.time >= from);
  if (snapshot.current && snapshot.current.time >= from) points.push(snapshot.current);

  const values = points.map((r) => r.mmol);
  const top = Math.max(12, ...values.map((v) => v + 1));
  const bottom = Math.min(2.5, ...values.map((v) => v - 0.5));
  const x = (time) => ((time - from) / (now - from)) * (width - 6) + 1;
  const y = (mmol) => ((top - mmol) / (top - bottom)) * (height - 4) + 2;

  const ctx = new DrawContext();
  ctx.size = new Size(width, height);
  ctx.opaque = false;
  ctx.respectScreenScale = true;

  ctx.setFillColor(new Color(PALETTE.green, 0.12));
  ctx.fillRect(new Rect(0, y(HIGH), width, y(LOW) - y(HIGH)));
  ctx.setStrokeColor(new Color(PALETTE.green, 0.4));
  ctx.setLineWidth(1);
  for (const limit of [LOW, HIGH]) {
    const edge = new Path();
    edge.move(new Point(0, y(limit)));
    edge.addLine(new Point(width, y(limit)));
    ctx.addPath(edge);
    ctx.strokePath();
  }

  if (points.length > 1) {
    const line = new Path();
    points.forEach((r, i) => {
      const p = new Point(x(r.time), y(r.mmol));
      if (i === 0) line.move(p);
      else line.addLine(p);
    });
    ctx.addPath(line);
    ctx.setStrokeColor(new Color(lineColor));
    ctx.setLineWidth(2);
    ctx.strokePath();
  }
  if (points.length > 0) {
    const last = points[points.length - 1];
    ctx.setFillColor(new Color(lineColor));
    ctx.fillEllipse(new Rect(x(last.time) - 3.5, y(last.mmol) - 3.5, 7, 7));
  }
  return ctx.getImage();
}

function addText(parent, text, font, color) {
  const t = parent.addText(text);
  t.font = font;
  t.textColor = new Color(color);
  t.lineLimit = 1;
  t.minimumScaleFactor = 0.6;
  return t;
}

function addHeader(parent, title, online) {
  const row = parent.addStack();
  row.centerAlignContent();
  addText(row, title, Font.mediumSystemFont(11), PALETTE.label);
  row.addSpacer();
  addText(row, "●", Font.systemFont(8), online ? PALETTE.green : PALETTE.red);
}

function addReading(parent, view, valueSize) {
  const row = parent.addStack();
  row.bottomAlignContent();
  addText(row, view.value, Font.boldRoundedSystemFont(valueSize), view.color);
  if (view.arrow) {
    row.addSpacer(4);
    addText(row, view.arrow, Font.boldSystemFont(valueSize * 0.6), view.color);
  }
  addText(parent, (view.delta ? view.delta + " " : "") + "mmol/l", Font.systemFont(12), PALETTE.muted);
}

function addFooter(parent, view) {
  addText(parent, view.status, Font.semiboldSystemFont(10), view.color);
  if (view.clock) addText(parent, "at " + view.clock, Font.systemFont(11), PALETTE.muted);
}

function buildWidget(family, snapshot, now, online) {
  const view = describe(snapshot, now);
  const widget = new ListWidget();
  widget.refreshAfterDate = new Date(now + REFRESH_AFTER_MS);

  // Lock screen widgets are drawn in one tint, so they carry texts only.
  if (family === "accessoryInline") {
    // iOS prints this right after the date, so it starts with a separator and names the unit to keep the two apart.
    // The time is left out while the reading is fresh; an old reading carries it, as nothing else marks it here.
    const value = snapshot.current ? view.value.replace(".", ",") + " mmol/l" : view.value;
    widget.addText(["|", value, view.arrow, view.stale && view.clock ? "(" + view.clock + ")" : ""].filter(Boolean).join(" "));
    return widget;
  }
  if (family === "accessoryCircular") {
    widget.addAccessoryWidgetBackground = true;
    const value = widget.addText(view.value);
    value.font = Font.boldRoundedSystemFont(20);
    value.minimumScaleFactor = 0.6;
    value.lineLimit = 1;
    value.centerAlignText();
    const below = widget.addText(view.stale ? view.clock || "?" : view.arrow || "·");
    below.font = Font.boldSystemFont(view.stale ? 9 : 13);
    below.centerAlignText();
    return widget;
  }
  if (family === "accessoryRectangular") {
    const top = widget.addText([view.value, view.arrow, view.delta].filter(Boolean).join(" "));
    top.font = Font.boldRoundedSystemFont(22);
    top.minimumScaleFactor = 0.6;
    top.lineLimit = 1;
    const below = widget.addText(view.status + (view.clock ? " · " + view.clock : ""));
    below.font = Font.systemFont(11);
    below.lineLimit = 1;
    below.minimumScaleFactor = 0.7;
    return widget;
  }

  widget.backgroundColor = new Color(PALETTE.card);
  widget.setPadding(14, 14, 14, 14);

  if (family === "medium") {
    const columns = widget.addStack();
    const left = columns.addStack();
    left.layoutVertically();
    left.size = new Size(118, 0);
    addHeader(left, "CGM", online);
    left.addSpacer();
    addReading(left, view, 38);
    left.addSpacer();
    addFooter(left, view);

    columns.addSpacer(12);
    const right = columns.addStack();
    right.layoutVertically();
    right.addImage(drawChart(snapshot, now, 3, 170, 92, view.color));
    right.addSpacer(6);
    const recent = snapshot.history;
    const days = sensorDaysLeft(snapshot.sensorActivatedAt, now);
    const stats = [
      sharePercent(recent, "inRange") === null ? null : "in range " + sharePercent(recent, "inRange") + " %",
      average(recent) === null ? null : "avg " + formatValue(average(recent)),
      days === null ? null : "sensor " + days + " d",
    ].filter(Boolean).join(" · ");
    // The chart covers 3 hours; the figures cover everything LibreLinkUp returns, about 12 hours.
    addText(right, stats, Font.systemFont(10), PALETTE.muted);
    return widget;
  }

  if (family === "large") {
    addHeader(widget, "GLUCOSE MONITOR", online);
    widget.addSpacer(8);
    addReading(widget, view, 46);
    widget.addSpacer(4);
    addFooter(widget, view);
    widget.addSpacer();
    widget.addImage(drawChart(snapshot, now, 12, 300, 140, view.color));
    widget.addSpacer(8);
    const recent = snapshot.history;
    const values = recent.map((r) => r.mmol);
    const days = sensorDaysLeft(snapshot.sensorActivatedAt, now);
    if (recent.length > 0) {
      addText(widget, "12 h · avg " + formatValue(average(recent)) + " · min " + formatValue(Math.min(...values)) + " · max " + formatValue(Math.max(...values)),
        Font.systemFont(11), PALETTE.muted);
      addText(widget, "low " + sharePercent(recent, "low") + " % · in range " + sharePercent(recent, "inRange") + " % · high " + sharePercent(recent, "high") + " %"
        + (days === null ? "" : " · sensor " + days + " d"), Font.systemFont(11), PALETTE.muted);
    }
    return widget;
  }

  addHeader(widget, "CGM", online);
  widget.addSpacer();
  addReading(widget, view, 40);
  widget.addSpacer();
  addFooter(widget, view);
  return widget;
}

function buildMessageWidget(family, message) {
  const widget = new ListWidget();
  if (family && family.startsWith("accessory")) {
    const t = widget.addText(family === "accessoryCircular" ? "!" : message);
    t.font = Font.systemFont(family === "accessoryCircular" ? 20 : 11);
    t.minimumScaleFactor = 0.6;
    return widget;
  }
  widget.backgroundColor = new Color(PALETTE.card);
  widget.setPadding(14, 14, 14, 14);
  addHeader(widget, "CGM", false);
  widget.addSpacer();
  const t = widget.addText(message);
  t.font = Font.systemFont(12);
  t.textColor = new Color(PALETTE.label);
  t.minimumScaleFactor = 0.7;
  widget.addSpacer();
  return widget;
}

/** The widget for this moment: live data, else the last data it saw (shown as such), else the reason. */
async function loadWidget(family, parameter, now) {
  const demo = /^demo\b\s*(\w*)/i.exec(parameter || "");
  if (demo) return buildWidget(family, demoSnapshot(demo[1].toLowerCase(), now), now, true);
  try {
    const snapshot = await fetchSnapshot(now);
    saveCache(snapshot);
    return buildWidget(family, snapshot, now, true);
  } catch (e) {
    const cached = e instanceof LluError && e.kind === "notSignedIn" ? null : loadCache();
    if (cached) return buildWidget(family, cached, now, false);
    return buildMessageWidget(family, e instanceof LluError ? e.message : "LibreWidget failed: " + e);
  }
}

// ---------- running inside the Scriptable app ----------

async function promptSignIn() {
  let message = "The LibreLinkUp (follower) account, not the LibreLink one. The password is kept in the iPhone keychain and sent only to Abbott's LibreLinkUp servers.";
  let email = "";
  for (;;) {
    const alert = new Alert();
    alert.title = "Sign in to LibreLinkUp";
    alert.message = message;
    alert.addTextField("E-mail", email);
    alert.addSecureTextField("Password", "");
    alert.addAction("Sign in");
    alert.addCancelAction("Cancel");
    if ((await alert.presentAlert()) === -1) return false;
    email = alert.textFieldValue(0).trim();
    try {
      await signIn(email, alert.textFieldValue(1));
      return true;
    } catch (e) {
      message = e instanceof LluError ? e.message : String(e);
    }
  }
}

async function runInApp(now) {
  if (!readKeychainJson(KEY_CREDENTIALS) && !(await promptSignIn())) return;
  const menu = new Alert();
  menu.title = "LibreWidget";
  menu.message = "Signed in. Add a Scriptable widget to the home or lock screen and choose LibreWidget as its script.";
  menu.addAction("Preview small");
  menu.addAction("Preview medium");
  menu.addAction("Preview large");
  menu.addDestructiveAction("Sign out");
  menu.addCancelAction("Close");
  const choice = await menu.presentSheet();
  if (choice === 3) {
    signOut();
    return;
  }
  if (choice < 0) return;
  const family = ["small", "medium", "large"][choice];
  const widget = await loadWidget(family, null, now);
  if (family === "small") await widget.presentSmall();
  else if (family === "medium") await widget.presentMedium();
  else await widget.presentLarge();
}

async function main() {
  const now = Date.now();
  if (config.runsInWidget || config.runsInAccessoryWidget) {
    Script.setWidget(await loadWidget(config.widgetFamily || "small", args.widgetParameter, now));
  } else {
    await runInApp(now);
  }
  Script.complete();
}

if (typeof __libreWidgetTest !== "undefined") {
  Object.assign(__libreWidgetTest, {
    classify, isStale, computeDelta, formatDelta, formatArrow, sharePercent, average, sensorDaysLeft, describe,
    parseTimestamp, parseReading, sha256Hex, login, fetchSnapshot, signIn, signOut, demoSnapshot, buildWidget, loadWidget, LluError, PALETTE,
  });
} else {
  await main();
}
