# Idle Plus (updated fork)
> **Disclaimer:** this is my (Tokerot's) continuation of
> [Uraxys's original Idle Plus mod](https://github.com/Uraxys/IdlePlus). I use
> AI-generated code in this fork.

A fork of [Uraxys/IdlePlus](https://github.com/Uraxys/IdlePlus), a mod for the game
[Idle Clans](https://www.idleclans.com/), brought up to date with the current game
(Unity 6, BepInEx 6 IL2CPP). Features the game now has built in were removed and new
ones were added.

**No automation.** The mod only collects and presents information. It never clicks a
button, confirms an offer or sends anything to the game server for you. The most it
does is switch screens and fill in a form that you then confirm or cancel yourself.

## Features
- **Best in slot**: a shield button by the Equipment/Pets buttons. It turns amber when
  you own better gear than you are wearing for the task you are doing. Click it for a
  slot-by-slot list: what you wear, the best you own, and anything better you could get
  at your level. The arrows show any other skill or combat style. **Compare** switches
  between what you are wearing and the loadout the skill auto-equips. A belt is suggested
  when the toolbelt upgrade for the skill is bought, so tools work from the inventory. It
  works from the items' own numbers and only shows information; it never equips anything.
- **Best loadouts for skills**: a button on the game's Loadouts popup (above the gear
  slots). One row per skill: your best gear for it, which of your loadouts already holds
  it or comes closest, and which loadout the skill auto-equips. **Guide** outlines what to
  click to make the loadout and set it for the skill. A **Search loadouts** box on the same
  popup filters the loadout list by name or by the gear inside, and the item tiles by name.
- **Best loadouts**: a button on the game's Combat loadouts popup. It works out, with the
  game's own damage estimate, which gear is best against every enemy, clan boss and Arcane
  Tower floor, and groups them into the fewest loadouts. A switch shows the best from the
  gear you own or from every item your levels allow. Results are kept per character and only
  rechecked for what changed. Loadouts live on the game's server, so the mod never makes or
  assigns one. Instead **Build** and **Assign** outline each thing to click in the game's own
  screens: the wrong slots in red, the right item in green, then the area tab, tower floor
  group and enemy to assign it to. Every click is yours. Event enemies, and Kronos at each
  weakness he can have, are listed apart since the game has no loadout setting for them.
  Typing in the popup's name box filters your loadouts by name or by the gear in them.
- **Remembered loadouts**: the game only loads your loadouts and auto-equip settings when
  you open them. The mod keeps the last it saw per character, so the windows above and the
  sell warning work straight after launch. It never asks the server for them itself.
- **Planner**: a window opened from Settings > Idle Plus. It shows what the Arcane Tower's
  loot and boss chests are worth at market prices, what the upgrades you lack cost (and what
  you are short of), and a suggested raid bag: the tools already in your bag are kept and
  the other places filled from your best loadouts. The raid bag is the one thing it can
  save for you, because the game keeps it in a file on your computer. A **Tallies** tab
  counts, from the day the mod first saw the character, gold earned and spent, enemies
  killed with the game open, and boss, raid and tower clears.
- **Item tooltips**: where an item comes from (tasks, enemies, raids, clan bosses, the
  tower, quests), a note when the game's shop pays more than the best buy order, and the
  shop price with your upgrades. Hold **Shift** to see the shop value, market value and
  ritual power of the whole stack.
- **Sell warning**: a warning on the sell screen when you are about to sell the last of an
  item that one of your loadouts uses.
- **Pets**: the pet info window shows the pet's picture, name and level and lays the game's
  figures out as a table with per day and per item rates. The plundering pet's task list
  shows the chance of success beside each task.
- **Small touches**: a setting for the "!" bubble on the Quests button (as the game shows
  it, only when a reward can be claimed, never); the items you looked up last listed under
  the empty search box on the player market; your ritual power beside the key counter in
  combat.
- **Find profitable skill**: a button next to "Train skill" on the task queue. It ranks
  skilling tasks by profit at the public market prices, in three lists: tasks you can do
  now in skills still under the level cap, tasks you can do now in any skill, and the best
  in the game with every level and the best gear. Gold per hour belongs to the game's
  premium task stats, so hourly figures only show if you have premium; without it the
  lists go by profit per action. It only shows information.
- **Bird Watching**: a just-for-fun skill that gains experience while you are idle. On its
  page the pets you own waddle in, watch the sky and wander off, and a bird flies over now
  and then: click it for an extra sighting. It exists only on your computer and has no
  effect on the real game.
- **Craft calculator**: a `$` button on crafting task cards. Enter how many you want and
  it compares buying the finished item with crafting it, using live market listings,
  what you own, and your upgrades and boosts (ingredient savings, double loot and so on).
  - Prices are checked against a fair market value worked out from current listings and
    the 1, 7 and 30 day averages, so outlier listings in a dry market are ignored.
  - Owned ingredients are not treated as free: they are valued at what current buy
    orders would pay for them.
  - A button next to each item to buy opens the market's buy offer form filled in.
    Posting the offer is left to you.
- **Market opportunities**: a button at the top of the player market that lists items
  currently for sale below what the game's shop pays for them (your own shop price,
  upgrades included), with the profit and a button that opens a filled-in buy offer.
- **Inventory columns**: on the inventory management screen, switch between **auto width**
  (as many columns as fit the window, 8 or more) and a **set width** you choose with `-`
  and `+`. It replaces the game's own "Keep 8 slots per row". Slots and labels rescale to fit.
- **Collapsible sidebar**: a small arrow next to "Account" shrinks the left sidebar to
  a strip of icons and gives the page the freed width.
- **Webhooks**: post boss and raid loot (with who was there), clan activity, clan events,
  milestones and your own progress to a Discord channel or your own server. Boss drops
  can also be saved to a spreadsheet file. All off until you set it up. See
  [WEBHOOKS.md](WEBHOOKS.md).
- **Update check**: when the game starts the mod looks for a newer version on this
  page. If there is one it offers to download and install it for you; otherwise it says
  nothing. Can be turned off in the settings.
- **Experience gained**: hover a skill's experience at the top of its page to see what
  you gained in the current session, plus the last hour once the session is longer than
  an hour and the last 24 hours once it is longer than a day. A session is a
  stretch of training that skill without a real break; switching between tasks within
  the skill doesn't end it.
- **Account tabs**: for playing several accounts. Each game window shows a strip with a
  tab per open window; clicking one brings that window forward in the same place, like
  tabs in a browser (also Ctrl+1..9 and Ctrl+Tab). A `+` starts another game window, a
  layout menu puts the windows side by side, stacked or in a grid, and only one window
  has a taskbar button. A red `X` closes every game window (it asks first), and the next
  time the game starts the same windows open again in the same layout. The strip folds
  into a small tab that can be slid along the top of the window. A tab is marked when
  that account went idle or died.
- **Downloadable texture packs**: the texture pack window lists packs you can download or
  update from this page with one click, and has a button to open your texture packs
  folder. A pack can be added as a folder or as a `.zip`.
- **Task queue time**: a total time estimate at the top of the task queue, including
  tasks set to run until out of materials.
- **Total wealth**: hover the gold display in the inventory. Wealth is saved per account,
  so default game mode accounts also show each other's wealth and a combined total.
  Works with several game windows open at once.
- **Texture packs**: change item and monster pictures. Several packs can be active at
  once, in a priority order you choose (Settings > Idle Plus > Texture packs...).
  Monster pictures from a pack are used everywhere a monster is shown: its card, the
  screen before a fight, the fight, and the exterminating page. For pack makers: an empty
  file `plugins/IdlePlus/dev/export-monsters.txt` makes the mod save the game's own monster
  pictures to `dev/monsters` as you open the combat areas.
- **Wallpaper per screen and per tab**: a texture pack can hold a different wallpaper for every
  screen, as `backgrounds/<screen>.png` or `.jpg` (for example `brewing.jpg`, `default.jpg`),
  and for every tab inside a screen, as `<screen>_<tab>` (`combat_haunted_graveyard.jpg`,
  `smithing_bronze.jpg`, or by position: `cooking_tab2.jpg`). The **Skill Wallpapers** pack on
  the releases page has a drawn landscape for all 27 screens and 41 tabs; the scripts that
  draw it are in `tools/wallpapers`.
- **Transparency sliders**: three sliders in the game's own Graphics settings (General tab) set how
  solid task cards, the other panels on a page, and the item and experience notices are, so more
  of a wallpaper shows through. Text, pictures, buttons and progress bars stay fully visible.
- **Colour themes**: recolour the interface with presets or a colour wheel (also reachable
  from the Graphics settings),
  including the picture buttons beside the inventory.
- **Top bar**: a slim bar above the game's own header holding the character tabs, the
  to-do list button and shortcuts to the mod's windows (wiki, profit finder, market,
  planner, gear, loadouts, clan XP, watchlist, colours). The game screen moves down to make
  room. Can be turned off.
- **Middle click menu**: middle click an item, enemy, task or skill tab for a small menu:
  its wiki page, its price history, or add it to the to-do list.
- **In-game wiki**: the [wiki](https://idleclans.wiki/) page of what you clicked opens
  inside the game, as simple text or as the full page
  (which keeps the wiki's calculators working). The full page needs Microsoft's WebView2
  runtime, which Windows 10 and 11 normally have; without it the text view is used.
- **To-do and shopping list**: notes you tick off, item goals that tick themselves when you
  hold enough, and level goals (type `mining 90`). An item goal can carry a price and a
  **Buy** button that opens the game's buy offer form filled in for you to confirm.
  The middle click menu adds an item; the craft calculator and profit finder can add what
  they list. Saved per character.
- **Price history**: from the middle click menu, a chart of its market price over a
  day, a week, a month or a year, with the amount traded and the offers standing now.
  Move the pointer over the chart for the figures at any point.
- **Price watchlist**: set a line on an item (`below 25`, `above 40`) and get a notice once
  each time the market crosses it.
- **Offer marks**: each of your own market offers says whether it is still the best price,
  or shows the price that now beats it.
- **Drop history and kill counts**: every drop is kept per character in a file and listed in
  the Planner. Enemy cards and the enemy popup show how many you have killed, and the
  enemy's loot window shows rare chances as odds ("1 in 2,000") with how many kills it has
  been since each last dropped.
- **Trade history**: items you send to players and receive from them, listed in the Planner.
- **Notice history**: the last 50 of the game's small notices, in the Planner, for the ones
  that went by too fast.
- **Skill unlocks**: a Planner page with your level in every skill and what the next levels
  open up.
- **Clan experience**: what each clan member gained over the last 24 hours and 7 days.
- **Boost info** (players with premium only): an "i" on skilling tasks showing where the
  task's speed, experience and item boosts come from. The game only knows these for the
  task being run, so the mod remembers them and works the rest of a skill out from one run.
- **Exterminating**: your assignment's progress on the monster's combat card and on the
  expert who gave it.
- **Smaller things**: what a storage's contents are worth in its title, the time on chat
  messages in your own time zone (12 or 24 hour), "Used for" on item tooltips, and the
  texture pack's picture on the enemy popup.
- **Market value** on items and **enhanced inventory stats**, from the original mod.

Removed from the original: chat commands and chat item display, profile viewer, edit
offer.

## Installation
1. Download BepInEx 6 for this game: **[direct download (BepInEx 6.0.0-be.788, Unity IL2CPP, Windows x64)](https://builds.bepinex.dev/projects/bepinex_be/788/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.788%2B5b766a3.zip)**. This is the exact build the mod was made with. Other builds are listed [here](https://builds.bepinex.dev/projects/bepinex_be); pick "Unity IL2CPP, Windows x64".
2. Open the game folder (right-click the game in steam > Manage > Browse local files).
3. Optionally, make a backup of Idle Clans (create a copy of the `Idle Clans` folder and rename it to `Idle Clans - Vanilla`).
4. Extract the contents of the BepInEx zip file directly into the game folder (`Idle Clans`).
5. Start the game by either running `Idle Clans.exe` or via Steam. BepInEx 6 will install automatically; it should only take a few seconds.
6. Close the game and download the latest version of the mod from the [releases page](https://github.com/Tokerot/IdlePlus/releases) (`IdlePlus-X.X.X.zip`).
7. Open the downloaded zip file and move `IdlePlus.dll` into the `plugins` folder (`Idle Clans/BepInEx/plugins/IdlePlus`). Texture packs go in `plugins/IdlePlus/texturepacks`.
8. Optionally, turn off the BepInEx console by going into the config (`Idle Clans/BepInEx/config/BepInEx.cfg`) and setting `Enabled` under `[Logging.Console]` to `false`.
9. Done, you can now start the game and enjoy Idle Plus!

Updating is even simpler, just download the latest version of the mod and replace the old one in the `plugins` folder.

## Contributing
Want to contribute? Great! Before you can start you must get the DLL files generated by BepInEx 
and move them into the libs folder in the root of the project.

This can be done after installing BepInEx, go into the BepInEx folder and copy both `core` and `interop` 
into the `libs` folder, after that your project should have all the dependencies needed to build
successfully.

The in-game wiki's full page view also needs two files from Microsoft's
[Microsoft.Web.WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2) package
(version 1.0.4370.26 is what the mod was built with): put `Microsoft.Web.WebView2.Core.dll`
(from `lib_manual/netcoreapp3.0`) and `WebView2Loader.dll` (from `runtimes/win-x64/native`)
in `libs/webview2`. They are built into `IdlePlus.dll`.

Feel free to open a pull request with your changes, I'll be happy to review them when I have the time.

## Tests
`IdlePlus.Tests/CraftSolverTest.cs` checks the craft calculator's maths. Compile it
together with `IdlePlus/src/Calculator/CraftSolver.cs` using any C# compiler and run it.

## License
MIT License

Copyright (c) 2024 Uraxys

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

### Third-party software
The released `IdlePlus.dll` contains Microsoft's WebView2 SDK files
(`Microsoft.Web.WebView2.Core.dll` and `WebView2Loader.dll`), used for the in-game wiki's
full page view, under this licence:

```
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```
