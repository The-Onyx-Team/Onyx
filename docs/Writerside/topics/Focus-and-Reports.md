# Focus, Reminders and Reports

Everything on this page is built on your devices from your encrypted data; the rules and saved reports are part of
the encrypted settings, so the server can't read them either.

## Focus mode

Focus mode nudges you whenever a **distracting** app comes to the front (by default the categories Social, Video
and Games; pick your own apps and categories on the **Focus** page). Start it on any device for 25 minutes up to
4 hours, or set regular times ("weekdays 9:00 to 12:00"); all your devices pick it up. You can limit it to some
devices.

By default Onyx doesn't block apps; it reminds you, about once every 10 minutes per app. Turn on **Block
distracting apps** to have them blocked instead while focus mode is on:

| Device | What blocking does |
|---|---|
| Android | A screen covers the app as soon as it opens, with the time focus mode ends and a button back to the home screen. It needs Onyx's accessibility service, the same one Stay in control uses (see below). |
| Windows | Onyx minimises the app's window within about two seconds and says so in a notification. |
| Linux (`onyx-agent`) | Can't block; it keeps nudging. |

Onyx itself, the home screen, settings and the phone app are never blocked. An app that is already open when a
scheduled focus time begins is blocked the next time it comes to the front.

### Pausing

While focus mode is on, the Focus page offers **Pause** for 5, 15, 30 or 60 minutes, or until the current focus time
ends ("Until 12:00", which skips it). The pause applies to all your devices and never runs past the end of the
current focus time, so the next scheduled one starts as usual. **Resume now** ends it early, and starting focus mode
by hand ends it too.

Changes made in the app take effect on the same device at once. Other devices pick them up within about a minute.
Before an Android phone blocks an app, it checks with the server if its settings are more than half a minute old, so
a phone doesn't block an app after focus mode was paused or ended elsewhere.

## Reminders

| Kind | When it notifies |
|---|---|
| **Take a break after** | After that long without a break of 5 minutes, and again every as long. |
| **Daily limit of** | Once a day, when the time today on the device reaches it. |

Each reminder can count all apps or only some apps and categories, can be limited to some devices, and can have
your own text.

## Where notifications appear

| Device | How often it checks | Notes |
|---|---|---|
| Android | every 15 minutes | Android doesn't allow background checks more often, so nudges can come a little late. Android 13 and newer ask for permission to notify. |
| Windows | every 30 seconds | while Onyx runs, also hidden in the notification area |
| Linux (`onyx-agent`) | every 30 seconds | desktop notifications through `notify-send` |
| Browser | – | The web dashboard only edits the settings. |

Each device decides on its own from what it records itself; a daily limit counts that device's time.

## Stay in control

Before an app opens, the phone asks a question; the app opens once you answer it correctly, **Not now** (or Back)
goes to the home screen. A wrong answer brings a new question. Set it up on the **Focus** page:

| Setting | |
|---|---|
| Questions | Mental arithmetic, capitals of the world, easy physics (forces, energy, heat, sound, light, electricity, magnetism, atoms, pressure, space), or your own questions (vocabulary, facts to learn). Answers ignore case, accents and punctuation; in physics the unit is optional. A phone with Onyx 0.1 asks arithmetic instead of physics until it is updated. |
| Ask again after | After a right answer the app opens without a question for this long (1 minute to 1 hour). |
| Exempt | Apps and categories that open as usual. The phone app, Onyx, the home screen, settings and keyboards never ask. |
| Devices | Only some phones; none picked means all. |

For your own questions, separate several right answers with a vertical bar: `colour|color`.

It works in the **Android app** only, and only after you allow it once: Android shows an app which other app is
in front immediately only through an accessibility service. Onyx's service receives nothing but that (no screen
content, nothing you type). On the Focus page tap **Open accessibility settings** and turn on **Onyx: Stay in
control**. On Android 13 and newer, apps installed outside Google Play first need **App info → ⋮ → Allow restricted
settings**. Changes saved on the phone apply at once; changes from another device arrive within a few minutes.

Like everything else, the settings (including your own questions) are end-to-end encrypted.

## Reports

The **Reports** page has two tabs:

- **Weekly report:** the week's screen time per day and device, top apps against the week before, categories,
  the trend over 8 weeks, the time of day and each device. **PDF** saves it as an A4 document.
- **My reports:** put together your own: a period (last 7 or 30 days, this or last month, the last 3 months, this
  year, or any dates up to a year), only some devices, apps or categories, and the parts you want (every day, top
  apps, top websites, categories, weekly trend, time of day, each device). Compared with the period of the same
  length just before. Save a report to run it again any time, and download it as a PDF.

### Own charts

Under **Own charts** in a report, add charts of your own. They show the report's period, devices, apps and
categories, after the parts you picked:

| Setting | Choices |
|---|---|
| Chart | **Bars** (stacked) or **Lines** over time, a **Ranking** compared with the period before, or a **Share** of the whole. |
| Shows | Screen time, or opens (for websites: visits). |
| Split by | Nothing (one total), app, category, device or website. Categories use your colours. |
| Over | Days, weeks (ISO week numbers), months, or an average weekday or hour of the day. |
| Show the top | How many apps, categories, … are shown on their own; the rest are summed up as **Other**. |

## See also

- [End-to-End Encryption](Encryption.md)
- [Linux Agent](Linux-Agent.md)
- [Android App](Android-App.md)
- [Overview of all articles](General.md)
