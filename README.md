# StashTagger

A small overlay for Path of Exile 2 that marks stash and inventory items **Market**, **Check**,
**Craft**, **Disenchant** or **Vendor** as you go through them. It also labels ritual rewards, expedition dealers, merchants and
other item windows, and currency you can send to its own stash tab.

This product isn't affiliated with or endorsed by Grinding Gear Games in any way.

![The filter editor](docs/filters.png)

## Is it allowed?

**Grinding Gear Games has not approved StashTagger, and nobody can promise it is safe to use.** They don't approve individual
tools, and say they can't guarantee whether a tool is allowed. You use it at your own risk.

What it does to stay close to their rules: it only acts when you press something, each press reads the screen or the
clipboard once, it sends nothing to the game but one copy (Ctrl+C), never clicks or moves the mouse for you, and never reads
the game's memory or changes its files.

Worth knowing: in towns and hideouts a left click that may have opened the stash is followed by one picture of the game window, to
label currency, and to know it is in a town StashTagger reads the area names in the game's log file. Both can be turned off in the
settings. With **Label with the first press** on (it is off at first) a press takes a picture **and** copies the item; whether that is
still one read per press isn't clear.

What isn't clearly allowed: prices come from the trade site's own search, which isn't in their developer documentation.
Nothing is searched unless you hold Alt or Ctrl with the side button, or turn on automatic prices in the market window's options.

## Install

Run `StashTagger-Setup.exe`. It installs for your Windows account only, in `%LOCALAPPDATA%\Programs\StashTagger`, and the
downloaded file can be deleted afterwards. Remove it from Windows' list of apps like any other program.

The file isn't signed, so Windows may warn that it doesn't know the publisher. **More info**, **Run anyway** continues.

A card shows for a few seconds when StashTagger starts, and when the game first comes to the front. It sits in the tray:
filters, settings, updates, exit. Play in windowed or windowed fullscreen. If the game runs as administrator,
StashTagger must too.

**Updates:** it asks GitHub for the latest version when it starts, and downloads only if you choose Update. The download must match
the fingerprint GitHub lists for the release. Turn the check off in the settings or the tray menu.

**Test versions** come out before a release and may have faults. To get them, choose **Test versions** under **Updates** in the settings
(Shift + side button, **General**), or **Get test versions too** in the tray menu. Choosing **Release versions** again offers the way back.

To use it without installing, rename the file to `StashTagger.exe` and run it.

Offline try-out on a picture (no keys, screen or clipboard):
`StashTagger.exe --demo screenshot.png out.png [cells.json]`

One market search by itself, from an item's copied text (uses the network):
`StashTagger.exe --search item.txt results.txt`

## Keys beside the mouse

Once a stash or the inventory has been read, a small list of the keys you can use follows the mouse over its items, on the
left, as the game's own does on the right. It goes by the mouse's position and the slots already found, and reads nothing.
Turn it off in the settings: **Keys beside the mouse**.

## Settings

Hold **Shift** and press the **side button**, then choose **General** (or tray, **Settings...**). Everything there works straight away.
To change a key, click it and press the new one, which can be a mouse button; Esc keeps the old one. A key can only do one thing,
and the game doesn't get the ones StashTagger uses, except the inventory key. The rest, such as nudging the grids, is in
`settings.json`, which that page opens; restart StashTagger after editing it.

## Keys

| key | does |
| --- | --- |
| Mouse side button 1 | On an item: tag it (hover it first). Well away from the items: scan (takes a picture and finds the grids). |
| Alt + side button 1 | The same, and look its price up. |
| Ctrl + side button 1 | Look the item up on the trade site and show the results in a window over the game. |
| Shift + side button 1 | Open the filters and settings. |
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

**Ctrl + Shift + left click**, or **Shift + Alt + left click** (Price Check), on an item opens the game's own market, so the labels hide. **Esc** brings them back with
their prices; if you close the market another way, the next side press does.

Each box says what to do: **Market** (list with Ange), **Check** (price check it), **Disenchant** or **Vendor**
(sell it for gold). **Craft** is a base or a good start worth putting currency into. **Skip** is something in a shop or reward
window that isn't worth taking. **Stash** is currency for a stash tab of its own. Very small slots use Mkt, Chk, Cft, Dis and Ven.

## Ritual, expedition and other windows

Hover an item in any window and press the **side button**, as in the stash. StashTagger looks for slots around the mouse, so no
window has to be known beforehand. If it can't make the slots out, the label goes where the mouse was. With `scanWithFirstItem`
off, the first press only takes the picture.

Clicking an item drops its label, and clicking anywhere else in the window drops them all, as that can be a reroll.

Waystones, tablets and logbooks with affixes get **Check**. Gems, omens, runes and other currency get their exchange value, see below.

## Currency for stash tabs

Press your inventory key (**I**) and every stack in the inventory gets **Stash**, except Scrolls of Wisdom. That press takes one
picture of the game window; nothing is copied. 

Opening the stash opens the inventory too. In towns and hideouts, a left click that may have opened it is followed by one picture
0.8 seconds later; nothing is copied. If you had to walk to the stash first, that picture can come too early: the first
**side button** press then does it. To know whether you are in a town, StashTagger reads the area names in the game's own log file
(`logs\Client.txt`) and uses nothing else from it. Turn this off in the tray menu, under **Label currency for stash tabs**:
**Also when a click opens the stash (towns and hideouts)**.

If your key isn't I, change it in the settings. The same key in the chat takes a picture too, which does nothing without an inventory.

Stacks are known by the number in their corner, and gems by the white numeral at the bottom right. Press the **side button** on one to have it read: its icon is remembered with its
kind, and it loses the label if you have no tab for that kind.

Turn it off, or untick the kinds you have no tab for, in the settings or the tray menu. The game
doesn't say which affinities you have set. Icons are kept in `%APPDATA%\StashTagger\icons.json`.

## What one press does

- First press on a tab: one capture of the game window for the layout. Nothing else.
- Scan (pressed off the items): one capture of the game window.
- Tag: sends the copy chord (Ctrl+C) once, then reads the clipboard once when the game fills it.
- **Label with the first press** in the settings (`scanWithFirstItem`) saves a press: every press on an item takes one
  capture **and** copies the item. The capture shows the green the game paints under the item, which is what puts the label in
  the right place. Grinding Gear Games' policy allows reading the screen or clipboard once per
  press; whether that means one of each is not clear, so it is off unless you turn it on.
- Shift + side button: opens the filter window. Reads nothing, sends nothing to the game.
- Ctrl + side button: one copy and one clipboard read, then one market search (a second if that finds next to nothing). No screen read.
- Holding a button does nothing more. No clicks, no mouse movement, no game memory. The only game file read is its
  log, for the area name (see Currency for stash tabs). The
  only network use is the market search below, the values on expedition stones and of the currency tab, and the update check; all can be turned off. The tag replaces what was on your clipboard.

## Expedition stones

With the list of rewards of a stone open (Runeshape Combinations), press the **side button** anywhere. Each reward gets its value at the
edge of the panel, for the whole stack, and the best is gold. They go away as soon as you press any other key or
mouse button, as walking off closes the panel, or after half a minute.

- It takes one picture and copies nothing. The names are read from the picture by Windows' own text recognition, on your computer.
- Values come from poe.ninja, which takes them from the game's currency exchange. A list is kept for an hour, also when you restart, so
  most presses ask for nothing. Only the league's name and the kind of currency are sent. After a failure it waits five minutes.
- "60 ex each" is the value of one: the number in front of that reward couldn't be read for certain.
- "-" has no known value there, such as gear. "?" means poe.ninja couldn't be reached.
- Turn it off in the settings: **Currency exchange values**.

## Gems, runes and other currency

Press the **side button** on a lineage gem, an uncut gem, a rune, an omen or any other currency, in the stash or a reward window, and it gets
the label **Value** with what the currency exchange pays for the whole stack. In the inventory the **Stash** label gets the value.
These come from the same poe.ninja lists, so they don't use up price checks. What the exchange doesn't trade, such as ordinary gems, gets no label.

## What the currency tab is worth

With the stash's currency tab open and the mouse over it but off the currency, press the **side button**. The total in exalted orbs shows under the
stash, and in divines too when it is large. It goes away when you click or press a key, or after half a minute.

- It takes one picture and copies nothing. Each place in that tab always holds the same currency, and the numbers are read from the picture.
- The values are the ones from poe.ninja described above. They are what the currency exchange pays, so selling everything at once would bring in less.
- Stacks that can't be read for certain or have no known value are left out, and it says how many. That goes for everything in the free slots at the bottom too.
- Shards count for a tenth of their orb at most.

## Filters

Hold **Shift** and press the **side button** (or tray, **Filters...**) to open the filter editor. Esc closes it.

- A **filter set** holds filters for Market, Check, Craft, Disenchant and Vendor. They are tried in that order and the
  first that matches decides; "Anything else" covers the rest.
- **Standard** and **Build examples** are built in and can't be changed. **Duplicate** one and edit the copy. Its numbers are
  starting guesses, not prices.
- **Use this set** makes the viewed set the active one (marked with a dot).
- A filter can ask for item types, rarity, item level, corrupted, identified, and groups of stats: all of them,
  at least so many, or none. For a stat that isn't in the list, type the mod with # for its number, such as
  `#% increased Light Radius`.
- An item has to pass every stat group. For a build, use two: at least 3 general stats, **and** at least 1 of the
  stats the build needs. Build examples has some ready made; only fire and light radius is switched on.
- **Base types** limits a filter to some bases, such as Sapphire Ring. That is how Standard finds white and magic rings, amulets and
  belts to craft on (from item level 75); the bases are those NeverSink's filter ranks highest.
- **Craft on**, below the filters, sets the rarest items that can get Craft: nothing, white, white and blue (the standard), or any.
  It goes for every filter set; rarer items go on to the other filters. It is kept on your computer and isn't part of an exported set.
- **Affix Score** adds up how good the affixes are for the item's type: about 1 for a great roll, more for movement speed,
  spirit or skill levels, and little for a weak one. Standard uses 4 for Market, 2 for Check, and 1.4 with an open affix
  for Craft. It is this app's own judgement, not market data.
- **Open Affixes** is at least how many affixes there is still room for.
- Changes save by themselves, and items already labelled update at once. The last item you read is shown with
  the filter that caught it.
- **Export** saves a set as one file to share. **Import** adds someone else's as a new set; it never replaces yours
  and isn't used until you choose it.

Your sets are in `%APPDATA%\StashTagger\filters`, outside the program folder, so updates leave them alone.
"Open Prefixes and Suffixes" only works when the copied text names prefixes and suffixes.

## Market search

Hold **Alt** with the **side button** to label an item and get the cheapest similar listing in its bottom left corner. Alt is let go for
the copy, as it pins the game's popups. If the game copies nothing for an item that already has a label, the price is for the item as it was
read before. At the limit for searches, the line under the stash says when the next one goes out. A press without
Alt never searches, and keeps a price already there. To price labels without Alt, set **Look prices up** in the market window's options;
that uses up the site's limit quickly. "..." is searching, "wait" is
holding back for the site's limit (it fills in by itself), A Check with two prices, such as
"1 regal ~1 ex", has a cheapest that is too low and a usual (middle) price that isn't. "none" is nothing similar for sale, "unid" is unidentified,
"-" is nothing to search by, "?" is a problem.

Hover an item, hold **Ctrl** and press the **side button** for a window with the ten cheapest and everything that was
searched for. Change it and search again, or open the same search on the trade site in your browser.

- **Like the game** searches for every mod of the item, each between 80% and 120% of its roll, as the game's own price check does.
- An item with two or more **fractured** mods that has fewer than three just like it on sale is compared with others that have the same
  fractured mods, whatever else is on them.
- "30 ex ~1 div" is the cheapest and the usual price, shown when the usual one is in a better currency.
- Listings of the last 3 days go first: a price left from longer ago is often one nobody can buy at. With fewer than three, a
  second search takes any age. If nothing at all is found, a label is priced by the four best mods, shown as "1 ex+": worth at least
  that. Each search counts towards the limits. Turn this off with **Listings of the last 3 days first** in the market window's options.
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

- Light radius, stun threshold and other weak rolls are left out unless a filter asks for them. The other ways of searching pick up to
  four stats, those your filters look for first, and add up life and resistances.
- **Like the game** (the default): armour and jewellery by their own mods, each from 80% to 120% of its roll, as the
  game's Price Check does. Weapons go by DPS. It finds few items, so a rare mix may find none.
- **Similar**: totals instead of single mods, at least 80% of each roll, no maximum. **Close match**: 90% to 110%. **Loose**: 80%, and one picked mod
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
- The footprint comes from the game's green highlight when it can be seen. With `scanWithFirstItem` off it is worked out from an
  older picture and can be wrong for some items.
- If a popup covers slots during a scan the status line says so. Those items are looked at again when you press
  on them. With `scanWithFirstItem` off they are placed by where the cursor is, so scan again off the items.
- "doesn't fit that slot" means the copied text didn't match the item's shape. Press it again: that takes a
  fresh picture of it.
- One stash grid, one inventory grid and one other window are looked for at a time.
- If no grid is found the label goes where the mouse was, and the status line says so. Setting the tab type with F9 overrides this.
- Nudge the overlay with the offset values in settings.json.

## Tried and not tried

- Used in the game on one computer: 2560x1440, windowed fullscreen, Windows 10.
- Other resolutions, ultrawide and other panel layouts: tested only on scaled and rearranged pictures.
- Quad tabs: tried on one real tab without a sub-tab row, and made-up pictures.
- Ritual, expedition and merchant windows: made-up pictures and pieces of a real stash tab only, not the windows themselves.
- Currency icons: told apart on jewels, rings and amulets from real pictures. Stack numbers: checked on real pictures with stacks of 1, 2, 4 and 6, and with the game's other digits drawn over real item art.
- HDR, and gamma or colour filters that change the slot colours: not tried.
- Item texts in languages other than English are not read.

## Build it yourself

Needs the .NET 10 SDK on Windows.

`dotnet test StashTagger.Tests`

`dotnet publish StashTagger -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o build`

Tests that need real screenshots are skipped: the pictures show chat and other players, so they aren't here. The setup file in a
release is the built `StashTagger.exe` under the name `StashTagger-Setup.exe`.

`tools/make_setup.sh` (Git Bash) makes that setup file: a numbered test build of the next version, such as 1.1.0-rc.1, or with
`--release` the version itself. The number in `StashTagger.csproj` only goes up after a release.

## Item sizes

Most gear types have one size. Shields and wands come in two, so those are looked up by base name in
`StashTagger/item-sizes.json`, built into the app. To refresh it after a patch: download
`base_items.min.json` from https://repoe-fork.github.io/poe2/, run
`python -I tools/make_sizes.py base_items.min.json StashTagger/item-sizes.json`, and rebuild. Unknown names
fall back to judging by the picture. Data: RePoE (repo marked MIT); game content belongs to Grinding Gear Games.

## Licence

MIT, see [LICENSE](LICENSE). The list of market stats comes from Exiled Exchange 2, see [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
