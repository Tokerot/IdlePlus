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
  at your level. The arrows show any other skill or combat style. It works from the
  items' own numbers and only shows information; it never equips anything.
- **Find profitable skill**: a button next to "Train skill" on the task queue. It ranks
  skilling tasks by profit at the public market prices, in three lists: tasks you can do
  now in skills still under the level cap, tasks you can do now in any skill, and the best
  in the game with every level and the best gear. Gold per hour belongs to the game's
  premium task stats, so hourly figures only show if you have premium; without it the
  lists go by profit per action. It only shows information.
- **Bird Watching**: a just-for-fun skill that gains experience while you are idle. It
  exists only on your computer and has no effect on the real game.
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
- **Inventory columns**: choose how many columns the inventory has (4 to 16) with `-`
  and `+` on the inventory management screen. Slots and labels rescale to fit.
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
- **Transparency sliders**: two sliders in the game's own Graphics settings (General tab) set how
  solid task cards and the other panels on a page are, so more of a wallpaper shows through.
  Text, pictures, buttons and progress bars stay fully visible.
- **Colour themes**: recolour the interface with presets or a colour wheel (also reachable
  from the Graphics settings),
  including the picture buttons beside the inventory.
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
