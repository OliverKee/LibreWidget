# LibreWidget on iPhone

The same reading as the Windows widget, as a home screen or lock screen widget on an iPhone. It is one script for [Scriptable](https://apps.apple.com/app/scriptable/id1405459188), a free app that runs JavaScript widgets, so there is nothing to build and no developer account is needed.

**Not a medical device.** A widget on an iPhone is refreshed when iOS decides, usually every 5 to 15 minutes and less often in Low Power Mode. It can therefore show an older value than the Windows widget does. Every widget prints the time of its reading, and the reading turns grey once it is more than 15 minutes old. Do not use it to make treatment decisions.

## Set up

You need a LibreLinkUp account that the sensor is shared with; see [Set up LibreLinkUp](../README.md#set-up-librelinkup).

1. Install **Scriptable** from the App Store.
2. Open [`LibreWidget.js`](LibreWidget.js) on the iPhone, copy all of it, and in Scriptable tap **+** and paste it. Name the script `LibreWidget`.
3. Run the script once (tap it) and sign in with the LibreLinkUp e-mail address and password.
4. Add a **Scriptable** widget to the home screen, long-press it, choose **Edit Widget** and pick `LibreWidget` as the script.

For the lock screen, add a Scriptable widget there the same way.

## What each size shows

| Size | Content |
|---|---|
| Small | Value, trend arrow, change, state and the time of the reading |
| Medium | The same, a chart of the last 3 hours, and time in range, average and sensor days over about 12 hours |
| Large | The same with a chart of the last 12 hours, minimum, maximum and the shares below, in and above range |
| Lock screen, circular | Value and trend arrow |
| Lock screen, rectangular | Value, arrow, change, state and time |
| Lock screen, inline | After the date: `\| 7,7 mmol/l →`; the time of the reading is added once it is out of date |

Colours are the ones of the Windows widget: green in range (3.9–10.0 mmol/l), red below, yellow above, grey when out of date. The dot in the corner turns red when LibreLinkUp could not be reached; the widget then shows the last reading it has, with its time.

To look at the widget without signing in, set the widget's **Parameter** to `demo normal`, `demo low` or `demo high`.

Tap the script in Scriptable again to preview a size or to sign out.

## Privacy

The e-mail address, the password and the session are stored in the iPhone keychain. They are sent only to Abbott's LibreLinkUp servers (`api-*.libreview.io`). The last reading is kept in Scriptable's cache folder so that it can be shown while offline; signing out deletes it. A wrong password is forgotten at once instead of being tried again on every refresh.

## Limitations

- The refresh interval is up to iOS, as described above.
- Units are mmol/l only; the range limits cannot be changed yet.
- If the account follows several people, the widget shows the first one.
- Tested with stand-ins for Scriptable and LibreLinkUp (`node --test ios/tests/librewidget.test.js`), not yet on a phone.
