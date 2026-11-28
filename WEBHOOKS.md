# Boss drops and webhooks

Idle Plus can record what happens in the game and, if you want, report it somewhere
else as it happens. It only passes on what the game already tells your client; it never
sends anything to the game.

## Boss drop log

Off by default. When turned on in Settings > Idle Plus, every boss
drop your client sees is added to `BepInEx/plugins/IdlePlus/boss-drops.csv`,
which opens in any spreadsheet program:

| column | meaning |
| --- | --- |
| `time_utc` | when it happened |
| `kind` | `clan-boss`, `group-boss` or `solo-boss` |
| `boss` | the boss |
| `player` | who received the item |
| `item`, `amount` | what they received |
| `to_clan` | whether it went to the clan instead of the player |
| `in_the_fight` | everyone in the fight at the time, separated by `;` |

Your client only knows about fights you are in.

## Webhooks

A webhook is an address the mod posts a small message to whenever something happens.
Nothing is sent until you enter an address and turn on at least one kind of report in
Settings > Idle Plus.

### Discord

In Discord: channel settings > Integrations > Webhooks > New webhook > Copy webhook URL.
Paste that address into the mod's webhook address field. Reports then appear in that
channel as readable lines, for example:

> **Malignant Spider** (clan boss) defeated - in the fight: Ann, Bob, Cid
> - Ann: 2x Spider Silk
> - Bob: 1x Venom Sac (to the clan)

Treat the address like a password: anyone who has it can post to your channel.

When you enter or change the address the mod posts one test message ("Idle Plus is
connected"), so you can see straight away that it works. For your own server that is a
`POST` to `/test`.

### Your own server

Any other address is treated as the base address of your server. Each report is a `POST`
with a JSON body; the token from the settings, if set, is sent as the `Authorization`
header.

```json
{
  "metadata": {
    "playerName": "PlayerName",
    "gameMode": "Default",
    "clanName": "ClanName",
    "timestamp": "1743177263",
    "clientVersion": "2.4.2"
  },
  "params": { "action": "..." }
}
```

Each kind of report has its own switch in Settings > Idle Plus, grouped the same way as
below. On your own server every report is a `POST` to the path shown, and `params` always
holds an `action` plus the listed fields.

#### Clan

| switch | `action` | path | fields |
| --- | --- | --- | --- |
| Clan actions | `application-received` | `/clan` | `player_applying`, `player_total_level`, `message` |
| | `member-joined-clan`, `member-left-clan`, `member-kicked` | `/clan` | `username` |
| | `member-promoted`, `member-demoted` | `/clan` | `new_rank`, `username` |
| | `leader-changed` | `/clan` | `new_leader`, `reason` (`claimed`, `leader-left`) |
| | `items-sent-to-vault`, `items-withdrawn-from-vault` | `/clan` | `items` (JSON text `{"<item id>": <amount>}`), `username` |
| | `item-withdrawn-from-vault` | `/clan` | `item_id`, `item_name`, `amount`, `username` |
| | `member-items-claimed` | `/clan` | `items`, `username` |
| | `clan-house-purchased` | `/clan` | |
| | `clan-upgrade-purchased` | `/clan` | `upgrade_type`, `username` |
| | `clan-boss-modifier-purchased` | `/clan` | `boss_type`, `modifier_type`, `username`, `new_tier` |
| | `skilling-ticket-received` | `/clan` | `skill`, `amount`, `username` |
| | `clan-quest-progressed` (own server only, too frequent for Discord) | `/clan` | `slot`, `objective_index`, `contributed`, `contributor_total` |
| Clan logins (other members and yourself) | `member-logged-in`, `member-logged-out` | `/clan` | `username` |
| Clan events | `start`, `stop` | `/minigame/{action}/{type}` | `type` |
| Clan boss parties | `clan-boss-party-called` | `/clan` | `username`, `boss_type` |
| | `clan-boss-fight-started` | `/clan` | `boss_type`, `players` (comma separated) |
| | `clan-boss-fight-joined` (someone joined a fight already under way) | `/clan` | `username`, `boss_type` |
| Clan chat | `clan-chat-message` | `/chat/clan` | `username`, `message` |

Clan chat only ever covers your clan's own channel, never the public channels. It posts
what other people wrote, so make sure your clan is fine with that.

#### Combat and loot

| switch | `action` | path | fields |
| --- | --- | --- | --- |
| Boss and raid loot | `boss-drop` | `/boss/drop` | `source` (`clan-boss`, `group-boss`, `solo-boss`), `boss`; extra `party` (names) and `loot` (list of `username`, `item_id`, `item_name`, `amount`, `to_clan`) |
| | `raid-ended` | `/raid/end` | `raid`, `wave`, `time_taken_ms`, `participant_count`; extra `party` and `loot` (with `kind`: `reward`, `extra`, `collection-box`) |
| | `afk-raid-ended` | `/raid/end` | `username`, `completed_runs`, `duration_ms`, `items` |
| Rare drops | `rare-drop` | `/combat` | `username`, `monster`, `item_id`, `item_name`, `amount` |
| Deaths, kill goals, raids | `player-died` (you, or anyone in a clan boss fight you are in; also sent when only "Clan boss parties" is on) | `/combat` | `username`, `where` (`combat`, `clan-boss`), `boss_type` |
| | `kill-goal-reached` | `/combat` | `username`, `continuing` |
| | `raid-started` | `/combat` | `username`, `raid` |

Solo boss drops are only sent if "Also loot from bosses you fight alone" is on.

#### Your account

| switch | `action` | path | fields |
| --- | --- | --- | --- |
| Task queue alerts | `task-queue` | `/player` | `username`, `notice` (`Paused`, `PausedIdle`, `Died`, `StartFailed`, `BackupStarted`...), `queue_finished`, `task_type`, `task_id`, `reason`, `skipped_steps` |
| | `disconnected` | `/player` | `username`, `reason` |
| Level-ups | `level-up` | `/player` | `username`, `skill`, `level` |
| Achievements | `achievement-unlocked` | `/player` | `username`, `achievement_id`, `name`, `difficulty` |
| Quests | `quest-completed` | `/player` | `username`, `quest`, `period` (`Daily`, `Weekly`) |
| | `exterminating-assignment-completed` | `/player` | `username`, `monster`, `points` |
| Market offers | `market-offer-created` | `/player` | `username`, `side` (`buy`, `sell`), `item_id`, `item_name`, `amount`, `price` |
| | `market-offer-completed` | `/player` | the same plus `total_gold`; `side` is empty for offers posted before this session |

#### Other players

| switch | `action` | path | fields |
| --- | --- | --- | --- |
| Milestones | `milestone` | `/milestone` | `username`, `type`, `source`, `skill`, `level`, `item_id`, `item_name`, `name`, `count`, `game_mode`, `clan` |
| Invitations and requests | `combat-invitation` | `/social` | `from`, `task_id` |
| | `raid-invitation` | `/social` | `from`, `raid` |
| | `clan-invitation` | `/social` | `from`, `clan` |
| | `friend-request` | `/social` | `from`, `total_level` |
| | `friend-added`, `friend-removed` | `/social` | `username` |
| | `combat-lobby-application`, `raid-lobby-application` | `/social` | `from` |
| | `items-received` | `/social` | `from`, `items` |
| Private messages | `private-message-received` | `/chat/private` | `username`, `message` |

Compared with the original mod: the game replaced daily clan quests with weekly ones, so
`daily-quests-updated`, `daily-combat-quest-progressed` and
`daily-skilling-quest-progressed` are gone and `clan-quest-progressed` takes their place.
The game no longer says which member made the progress.

A failed report is tried three times and then dropped.

### Several game windows

With several game windows open on one computer, each thing is reported once, however many
of the windows were told about it. All windows use the same settings, and must run the
same version of the mod. Windows on different computers don't know about each other, so
two clan members who both run webhooks to the same channel will both post.

## Adding a report

Add a method to one of the `WebhookPatches` files in `IdlePlus/src/Webhooks`, register it in
that file's `Apply` method and call `Report`. A new switch needs an entry in `WebhookKind`
and in `ModSettings.Hooks`.
