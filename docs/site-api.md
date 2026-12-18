# How the mod talks to optcgtrainer.com

The mod never sees your cookies or your password. You link the sim once, like a TV, and the site gives the mod a
**device token** that can do only what's listed under *Using the token*.

## Linking (device flow)
1. The mod asks for a code: `POST /api/device/start` `{ "name": "OPTCGSim on <PC name>" }`
   → `{ deviceCode, userCode: "ABCD-EFGH", expiresIn: 600, interval: 2 }`. No cookies, no token.
2. The mod opens `https://optcgtrainer.com/?link=ABCD-EFGH` in your browser and shows the same code in the sim.
   (The mod builds this address itself: it doesn't open addresses sent by the server.)
3. On the site, signed in, you see the code, how long ago it was requested and, if it was requested from another network,
   a warning ("if someone sent you this link, don't link"). **Link** → `POST /api/device/confirm` (403 if the account isn't Pro).
4. Meanwhile the mod polls `POST /api/device/poll { deviceCode }` → `pending`, then **once** `{ status: "linked", token }`.
   Codes expire after 10 minutes; requests are rate-limited.

## Using the token
`Authorization: Bearer <token>` (with it the server ignores cookies). Allowed, everything else is refused:
- `GET /api/me` — also answers when the account isn't Pro, like the next one (the others: 403). See *Pro access* below.
- `DELETE /api/device/self` — this link is removed. The mod sends it with the old token after you link another account.
- `POST /api/replays` — body: the game log as OPTCGSim wrote it; headers `X-File-Name`, `X-Played-At`, `X-Match-Kind`, `X-Match-Format`
- `POST /api/replays/:id/notes` — `{ line, body }`, only on your own games, only private notes
- `PUT /api/replays/:id/public` (*Share link*), `GET /api/shared-replays` (which of your replays are public) and `GET /api/replays/:id`
  (*Watch Shared Replay*)
- from 0.5.0, the Event Coach: `GET /api/coach/games?since=<rev>` (the games you logged by hand in the Chrome extension)
  and `PUT /api/coach/state` (a summary of your plan: the event, and games, wins and losses for each day; no names, no logs).
  With an account it hasn't sent it to yet, the mod reads `GET /api/coach/state` first: if the account already has an event from
  another PC, it stays there until you set one up on this PC
- the Regional coach: `GET /api/coach/regional` and `PUT /api/coach/regional/:kind/:id`, where `kind` is `plan` (event, bedtime, builds,
  matchup targets), `curve` (win-rate references and goals of a matchup), `sleep` (a check-in) or `game` (when, leaders, who went first,
  result, mood, opponent's level, your note)

A game and its notes are uploaded only with the account they were played with: the mod keeps the user `id` of `GET /api/me` in each game
(`owner` in `matches\<id>.json`, the rule is in `plugin/MatchFile.cs`). With another account linked they wait on the PC.

`line` is how many lines OPTCGSim had written to the log when you opened the note: on the site the note goes to the
moment of the game at that line. The token is stored in `%LOCALAPPDATA%\OPTCGTrainer\account.json`, it's sent only to the
site in the mod settings, never through a redirect, and you can remove it any time from Settings → *OPTCGSim linked*.

## Pro access (from 0.8.0)
The mod works only while the linked account is Pro (`plugin/ProRule.cs` is the rule, `plugin/ProGate.cs` the switch). It reads two
fields of `user` in `GET /api/me`: `isPro`, and `proAccessUntil` (ISO date; missing or `null` = no known end).
- It's on when, at the last good answer, `isPro` was true, `proAccessUntil` hasn't passed, and that answer is less than 7 days old.
  If the site says the account is Pro but for this PC `proAccessUntil` has already passed (its clock is ahead), the answer is good
  for 6 hours.
- It asks when OPTCGSim starts, right after linking, every 6 hours, when `proAccessUntil` passes, with *Check again*, and when any
  request gets a 403. If the site doesn't answer it keeps the last answer and tries again every 5 minutes (every 30 seconds while
  it's paused).
- The last answer is kept in `%LOCALAPPDATA%\OPTCGTrainer\pro.json`, signed: a file changed by hand doesn't count.
- It turns off only in the main menu, never during a game. Nothing on the PC is deleted, and games and notes the site refused
  meanwhile are uploaded when the account is Pro again.
