# StashTagger

A small overlay for Path of Exile 2 that marks stash and inventory items **Market**, **Check**,
**Disenchant** or **Vendor** as you go through them.

This product isn't affiliated with or endorsed by Grinding Gear Games in any way.

![The filter editor](docs/filters.png)

## Is it allowed?

**Grinding Gear Games has not approved StashTagger, and nobody can promise it is safe to use.** They don't approve individual
tools, and say they can't guarantee whether a tool is allowed. You use it at your own risk.

What it does to stay close to their rules: it only acts when you press a button, each press reads the screen or the
clipboard once, it sends nothing to the game but one copy (Ctrl+C), never clicks or moves the mouse for you, and never reads
the game's memory or changes its files.

What isn't clearly allowed: prices come from the trade site's own search, which isn't in their developer documentation.
Turn that off with "Prices on labels" in the market window's options, and don't use Ctrl + side button.

## Install

Run `StashTagger-Setup.exe`. It installs for your Windows account only, in `%LOCALAPPDATA%\Programs\StashTagger`, and the
downloaded file can be deleted afterwards. Remove it from Windows' list of apps like any other program.

The file isn't signed, so Windows may warn that it doesn't know the publisher. **More info**, **Run anyway** continues.

A card shows for a few seconds when StashTagger starts, and when the game first comes to the front. It sits in the tray:
filters, keys and settings, updates, exit. Play in windowed or windowed fullscreen. If the game runs as administrator,
StashTagger must too.

**Updates:** it asks GitHub for the latest version when it starts, and downloads only if you choose Update. The download must match
the fingerprint GitHub lists for the release. Turn the check off in the tray menu.

To use it without installing, rename the file to `StashTagger.exe` and run it.

Offline try-out on a picture (no keys, screen or clipboard):
`StashTagger.exe --demo screenshot.png out.png [cells.json]`

One market search by itself, from an item's copied text (uses the network):
`StashTagger.exe --search item.txt results.txt`

## Keys (tray, Keys and settings..., then restart)

| key | does |
| --- | --- |
| Mouse side button 1 | On an item: tag it (hover it first). Well away from the items: scan (reads the screen once and finds the grids). |
| Ctrl + side button 1 | Look the item up on the trade site and show the results in a window over the game. |
| Shift + side button 1 | Open the filters. |
| F8 | Clear all tags |
| F9 | Stash grid: auto, normal, quad (scan again afterwards) |

The keys only act while the game is in front; everywhere else they behave as usual.

## One tab

1. Open the stash and press the **side button** once. That looks at the layout.
2. Hover an item, press the **side button**. Repeat.
3. Changed tab: the colours clear. Just carry on; your next press reads the new layout.
4. Opened or closed a panel so things moved: side-click off the items to scan again.

Esc, Space, the left/right arrows, and clicking a stash tab or a close button clear the colours. Other ways of
closing the stash or changing tab can be added as `closeKeys` in settings.json; otherwise press **F8**.
Typing a space in the stash search box clears them too.

**Ctrl + Shift + left click** on an item opens the game's own market, so the labels hide. **Esc** brings them back with
their prices; if you close the market another way, the next side press does.

Each box says what to do: **Market** (list with Ange), **Check** (price check it), **Disenchant** or **Vendor**
(sell it for gold). Very small slots use Mkt, Chk, Dis and Ven.

## What one press does

- First press on a tab: one capture of the game window for the layout. Nothing else.
- Scan (pressed off the items): one capture of the game window.
- Tag: sends the copy chord (Ctrl+C) once, then reads the clipboard once when the game fills it.
- `"scanWithFirstItem": true` in the settings saves a press: the first press on a tab, or on an item that may have moved,
  takes the capture **and** copies the item. Grinding Gear Games' policy allows reading the screen or clipboard once per
  press; whether that means one of each is not clear, so it is off unless you turn it on.
- Shift + side button: opens the filter window. Reads nothing, sends nothing to the game.
- Ctrl + side button: one copy and one clipboard read, then one market search. No screen read.
- Holding a button does nothing more. No clicks, no mouse movement, no game memory or files. The
  only network use is the market search below and the update check; both can be turned off. The tag replaces what was on your clipboard.

## Filters

Hold **Shift** and press the **side button** (or tray, **Filters...**) to open the filter editor. Esc closes it.

- A **filter set** holds filters for Market, Check, Disenchant and Vendor. They are tried in that order and the
  first that matches decides; "Anything else" covers the rest.
- **Standard** and **Build examples** are built in and can't be changed. **Duplicate** one and edit the copy. Its numbers are
  starting guesses, not prices.
- **Use this set** makes the viewed set the active one (marked with a dot).
- A filter can ask for item types, rarity, item level, corrupted, identified, and groups of stats: all of them,
  at least so many, or none. For a stat that isn't in the list, type the mod with # for its number, such as
  `#% increased Light Radius`.
- An item has to pass every stat group. For a build, use two: at least 3 general stats, **and** at least 1 of the
  stats the build needs. Build examples has some ready made; only fire and light radius is switched on.
- Changes save by themselves, and items already labelled update at once. The last item you read is shown with
  the filter that caught it.
- **Export** saves a set as one file to share. **Import** adds someone else's as a new set; it never replaces yours
  and isn't used until you choose it.

Your sets are in `%APPDATA%\StashTagger\filters`, outside the program folder, so updates leave them alone.
"Open Prefixes and Suffixes" only works when the copied text names prefixes and suffixes.

## Market search

Labels get the cheapest similar listing in the bottom left corner, Market and Check items first. "..." is searching, "wait" is
holding back for the site's limit (it fills in by itself), A Check with two prices, such as
"1 regal ~1 ex", has a cheapest that is too low and a usual (middle) price that isn't. "none" is nothing similar for sale, "unid" is unidentified,
"-" is nothing to search by, "?" is a problem.
**Options** in the market window can price only Market and Check, or nothing.

Hover an item, hold **Ctrl** and press the **side button** for a window with the ten cheapest and everything that was
searched for. Change it and search again, or open the same search on the trade site in your browser.

- The filters label an item at once; the price then decides, if it can. Market: even the cheapest is worth selling for.
  Check: the cheapest is low but the middle one isn't. Otherwise Disenchant or Vendor, whichever your filters use for
  items not worth selling. With no price, or one that can't be judged, the filters' label stays.
- **Options** sets what is worth selling for: an amount and a currency, in the order divine, chaos, exalted, regal,
  augmentation, transmutation. Better currencies count too and lesser ones don't. No exchange rates are known: one coin is
  taken to beat up to 20 of a lesser one, and past that the site's own order decides, or the filters' label stays.
- The cheapest listing is not what an item is worth: it can be bait, or a seller who never answers.
- Searches use the same address as the trade site's own page, as Exiled Exchange 2 does. Grinding Gear Games does not list it
  in its developer documentation and has not approved this. No account is used; only the search itself is sent.
- One search at a time, at most half of what the site allows: 2 in 10 seconds, 7 a minute, 15 in 5 minutes, 150 in 6 hours.
  The site's own count is followed, so searches in your browser are included. The same search is reused for 10 minutes.
- If the site refuses or asks to slow down, all searches stop for a while and nothing is retried until then.

- It picks the stats your active filters look for, strongest first, up to four. Light radius, stun threshold and
  other weak rolls are left out unless a filter asks for them. Life and resistances are added up.
- **Similar**: at least 85% of each roll, no maximum. **Close match**: 90% to 110%. **Loose**: 80%, and one picked mod
  may be missing. Armour and DPS totals are always required. Any number can be changed.
- Uniques are searched by name. Charms, and items with no stats worth picking, are searched by their base. Runes and enchants are ignored.
- **League** must be spelled as the trade site spells it. Change it there when a new league starts.
- Under **Options**, turn off "Search as soon as I Ctrl + click" to see the window first.

Options are kept in `%APPDATA%\StashTagger\market.json`. Stat ids come from Exiled Exchange 2 (MIT, see
THIRD-PARTY-NOTICES.txt). To refresh them: download its `stats.ndjson`, run
`python -I tools/make_trade_stats.py stats.ndjson StashTagger/trade-stats.json`, and rebuild.

## Limits

- Left-clicking a labelled item (to move it, or hand it to a vendor) drops its label. That reads nothing, so the
  label goes even if the item stays; press the side button on it to label it again.
- Rescan per tab and whenever a panel moves.
- The footprint is worked out from the picture and can be wrong for some items.
- If a popup covers slots during a scan the status line says so. Those items are looked at again when you press
  on them. With `scanWithFirstItem` off they are placed by where the cursor is, so scan again off the items.
- "doesn't fit that slot" means the copied text didn't match the item's shape. Press it again: that takes a
  fresh picture of it.
- Only one stash grid and one inventory grid are looked for.
- If no grid is found nothing is coloured; the status line says so. Setting the tab type with F9 overrides this.
- Nudge the overlay with the offset values in settings.json.

## Tried and not tried

- Used in the game on one computer: 2560x1440, windowed fullscreen, Windows 10.
- Other resolutions, ultrawide and other panel layouts: tested only on scaled and rearranged pictures.
- Quad tabs: tried on one real tab without a sub-tab row, and made-up pictures.
- HDR, and gamma or colour filters that change the slot colours: not tried.
- Item texts in languages other than English are not read.

## Build it yourself

Needs the .NET 10 SDK on Windows.

`dotnet test StashTagger.Tests`

`dotnet publish StashTagger -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o build`

Tests that need real screenshots are skipped: the pictures show chat and other players, so they aren't here. The setup file in a
release is the built `StashTagger.exe` under the name `StashTagger-Setup.exe`.

## Item sizes

Most gear types have one size. Shields and wands come in two, so those are looked up by base name in
`StashTagger/item-sizes.json`, built into the app. To refresh it after a patch: download
`base_items.min.json` from https://repoe-fork.github.io/poe2/, run
`python -I tools/make_sizes.py base_items.min.json StashTagger/item-sizes.json`, and rebuild. Unknown names
fall back to judging by the picture. Data: RePoE (repo marked MIT); game content belongs to Grinding Gear Games.

## Licence

MIT, see [LICENSE](LICENSE). The list of market stats comes from Exiled Exchange 2, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
