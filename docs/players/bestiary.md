# Bestiary

The Bestiary is an optional built-in mod that records the enemies you meet and what you learn about them. It is off by default.

## Turning it on

Open **Mods → Installed → Memoria → Settings** in the game and switch on **Bestiary** under **Other**. The **Bestiary** command then appears in the main menu between Switch and Card. Switching the mod off removes the command and its setting again; everything already recorded stays in your saves.

## What it records

Each enemy is listed by its battle model number (`c0mNNN`). An enemy appears once you have met it in battle. Its page fills in as you learn more:

- **Scan** reveals its stats, elements, status resistances and 3D model.
- **Draw** reveals a spell after a Draw that added magic to your stock, or after a successful Cast. A Stock that gained nothing reveals nothing.
- **Drops** reveal an item only when it actually entered your inventory. An item refused because you already hold 100 is not recorded.
- **Mug** reveals an item only when it actually entered your inventory. A Mug at the item limit still marks the enemy as mugged.
- **Card** reveals the card after you use Card on the enemy.
- **Devour** reveals the effect you received. Bosses and story enemies that cannot be devoured leave this out.
- **Defeated** counts each enemy taken out by any means other than fleeing.

An enemy whose every fact is known gets a ★.

## Saves and New Game+

The Bestiary belongs to each playthrough. A new game starts with an empty Bestiary and loading a save restores that save's Bestiary. New Game+ carries the finished run's Bestiary over, including which enemies you scanned. Saves made before the Bestiary existed show the enemies their Scan history and drop history already know.

## Browsing

The first screen lists regions, then **All enemies**. Some regions, such as Ultimecia Castle, stay hidden as ??? until you meet one of their enemies or reach the disc that opens them. **Settings → Interface & Language → Bestiary list** chooses whether a list shows only the enemies you have found (the default) or every enemy with ??? for the ones still missing.

On an enemy's page the hints at the bottom name your own controls. Change the page, the level and the enemy with the keys they show. The level starts at your party's level; the Card control returns to it. Scanned enemies turn slowly; Confirm stops or restarts the turning.

The first time the Bestiary opens after the game starts or mods change, it reads the battle files in the background and shows **Reading enemy data…** for a moment.

## For mod authors

`Mods/Memoria/Bestiary/bestiary/rules.json` lists the regions, the disc that reveals a hidden region (`unlockDisc`) and the enemies Devour cannot take (`notDevourable`), by battle model number. If the file is invalid the Bestiary stays off and the menu is unchanged.
