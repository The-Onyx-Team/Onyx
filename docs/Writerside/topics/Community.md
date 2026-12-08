# Community, Badges and Events

The community page (**Community** in the navigation, `/community`) is shared by everyone signed in to the same
Onyx server. It shows badges, a leaderboard and events (challenges such as "a month without TikTok"). It is not
public: only signed-in users of the server see it.

Usage stays end-to-end encrypted. Badges and event results are worked out on the user's own devices from their
decrypted data; the server only stores the result, and only for users who take part.

## Badges

Badges are earned automatically when the goals or community page is opened. Onyx looks at the last 127 days of usage
and the goals, and keeps every badge it finds in the encrypted settings with the day it was first earned. A badge,
once earned, is never taken away, even when the data it came from is older than the window.

| Badge | Earned for |
|---|---|
| First week | Screen time recorded on 7 days |
| Goal setter | Setting a first goal |
| One week strong / A month of habit / Hundred days | A daily goal kept 7, 30 or 100 days in a row |
| Four good weeks | A weekly goal kept 4 weeks in a row |
| Light day | A day (that is over) with less than an hour of screen time |
| Light week | A finished week with less than 14 hours, recorded on at least 5 days |
| Cutting back | A finished week with at least a fifth less screen time than the week before (both recorded on at least 5 days) |
| Quiet nights | 7 recorded days in a row without screen time between midnight and 5 am |
| Event badges | Completing an event |

Days without any recorded time count as "Onyx didn't record", not as "no screen time", so turning a device off
doesn't earn badges. Hidden apps and categories still count for badges and events, so hiding an app doesn't earn
them either. The catalogue is `BadgeCatalog` and the rules are `BadgeEvaluator`
(`src/Onyx.App/Onyx.App.Shared/Services/Community/`); a badge's id must never change once released.

### Showing badges

Showing badges is off by default. Turning on **Show my badges on the community page** (on the community page or in
Settings → Community page) stores the badges with the user name on the server, readable, so that others can see
them on the leaderboard. Turning it off deletes them from the server; they stay in the encrypted settings.

The server can't check most badges, since it can't read usage. It accepts only the ids it knows (`Badges.Known` in
`CommunityDto.cs`, which must list every id of `BadgeCatalog`) and leaves out others, such as badges of a newer
version. It does check event badges: it keeps one only if the user's participation in that event is marked
completed.

If turning it off can't reach the server, the setting stays on and the page says so; the next time the goals or
community page opens, a profile still on the server while the setting is off is deleted.

## Events

An event has a title, a description, a first and last day (at most 92 days), and a rule: what counts, and at most
how many minutes a day. Time counts when it matches any of:

- apps by name, as Onyx shows them (websites linked to the app in Settings count too),
- websites, including their subdomains,
- app identifiers such as `android:com.zhiliangapp.musically`, for apps named differently per platform,
- categories (each user's own),
- device platforms (`Android`, `Wear OS`, `Windows`, `Linux`).

With all lists empty, all screen time counts. A limit of 0 means none at all.

Users join an event on the community page. Their devices evaluate it in the user's time zone each time the goals or
community page opens, and report only the status (joined, on track, missed, completed) and the number of days kept.
A day over the limit fails the event at once. Once the last day is over and every day was kept, the event is
completed and its badge is earned. Usage is loaded from the start of every joined event without a result yet, even
when that is longer ago than the badge window. Failed and completed are final: the server refuses any later change,
and accepts completed only once the last day is over in the first time zone (10:00 UTC that day). Others see how many people take part and how many are on track, completed or
missed; never who.

### Who can create events

Admins of the server create, edit and delete events. They are listed by email address in the server settings:

```
Onyx__Admins__0=you@example.com
Onyx__Admins__1=someone@example.com
```

In Development, `admin@admin.com` (the seeded account) is an admin.

Deleting an event removes it from the page and removes the participations that didn't complete it. If anyone
completed it, the event is kept, marked deleted (`DeletedAt`), with their participations, so their badges stay on
the community page with the event's title. It goes away when the last of them leaves it.

## Research articles

The public page **What the research says** (`/learn`, linked from the landing page and the community page) has short
articles on screen time, attention, sleep and habits, each with its sources. They are Markdown files in
`src/Onyx.App/Onyx.App.Shared/Content/Articles/` with a front matter block (title, summary, order, minutes,
updated, sources); the text cites sources as `[1]`. A unit test checks that every citation has a source and every
source is cited.

## API

| Endpoint | Purpose |
|---|---|
| `GET /api/community` | Counts, leaderboard (top 50), the user's own profile and rank, events with counts and the user's participation |
| `PUT` / `DELETE /api/community/profile` | Show (replace) or remove the user's badges |
| `POST /api/community/events`, `PUT` / `DELETE /api/community/events/{id}` | Manage events (admins) |
| `POST` / `DELETE /api/community/events/{id}/join` | Join or leave |
| `PUT /api/community/events/{id}/status` | Report the status worked out by the device |

## See also

- [End-to-End Encryption](Encryption.md)
- [Self-Hosting](Self-Hosting.md)
- [Overview of all articles](General.md)
