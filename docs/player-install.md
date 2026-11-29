# Joining the game from a Windows PC

This is for a friend who just wants to **play** in afterian's modded co-op game. You don't build anything and you don't need any developer tools. It takes about 10 minutes the first time, and a couple of minutes each time the mods change.

You need:

- **Stardew Valley** on Steam (version 1.6 or newer), started at least once.
- To be **Steam friends** with the host (or get an invite code from them, see the end).
- An **empty cabin** on the host's farm. The host builds that (Robin's shop, or it comes with the farm). Ask them.

---

## 1. Install SMAPI (once)

SMAPI is the free mod loader every Stardew mod needs.

1. Go to **https://smapi.io** and click the big green **Download SMAPI** button. Pick the normal download (it may ask you to wait a few seconds on Nexus Mods).
2. Open your **Downloads** folder, right-click the SMAPI zip > **Extract All...** > **Extract**.
3. Open the new folder and double-click **install on Windows.bat**. If Windows says "Windows protected your PC", click **More info** > **Run anyway**.
4. In the black window, type **1** and press **Enter** to install. It finds the game by itself.
5. At the end it shows a line for Steam's **Launch Options**. Copy it. Then in Steam: right-click **Stardew Valley** > **Properties** > **General** > **Launch Options**, and paste it there. It looks like this (your path may differ):

   ```
   "C:\Program Files (x86)\Steam\steamapps\common\Stardew Valley\StardewModdingAPI.exe" %command%
   ```

From now on, pressing **Play** in Steam starts the game with mods. You'll see a black SMAPI console window open next to the game. That's normal; leave it open.

---

## 2. Find your Mods folder

In Steam: right-click **Stardew Valley** > **Manage** > **Browse local files**. A folder opens. Inside it is a folder called **Mods** (SMAPI made it). Keep this window open, you'll put the mods in there.

---

## 3. Download the mod pack

All of afterian's mods are on one page:

**https://github.com/afterian/stardewmodmaster/releases/tag/test-latest**

Under **Assets**, download **every file whose name ends in `-test.zip` or `-test.mod`** (skip the two "Source code" ones). Right now that's 7 files:

- StardewModMaster-test.zip
- StardewBaddies-test.mod
- StardewEnergistics-test.mod
- StardewFisherman-test.mod
- StardewFoodTime-test.mod
- StardewMeow-test.mod
- StardewThaumaturge-test.mod

If your browser warns that a file "isn't commonly downloaded", choose **Keep**.

---

## 4. Put them in the Mods folder

The `.mod` files are ordinary zip files with a different name, so Windows needs them renamed first.

1. In **Downloads**, right-click each `.mod` file > **Rename**, and change the end from `.mod` to `.zip` (for example `StardewMeow-test.zip`). Click **Yes** when Windows asks if you're sure.
   - Can't see the `.mod` at the end of the name? In File Explorer click **View** > **Show** > **File name extensions** (Windows 10: **View** tab > tick **File name extensions**).
2. Open each zip (double-click it). Inside is **one folder** (for example `StardewMeow`). Drag that folder into the **Mods** folder from step 2.

When you're done, your Mods folder has these folders (plus the two SMAPI put there, `ConsoleCommands` and `SaveBackup`; leave those alone):

```
Mods
  StardewBaddies
  StardewEnergistics
  StardewFisherman
  StardewFoodTime
  StardewMeow
  StardewModMaster
  StardewThaumaturge
```

---

## 5. Start the game and join

1. Press **Play** in Steam. The SMAPI window lists the mods it loaded, each with a version like `0.1.0-build.38`. There should be no red text about these mods.
2. In the game: **Co-op** > **Join**. The host's game shows up there once they've opened their farm for co-op (Steam friends see it automatically). Pick it, then pick the empty cabin and make your character.

**Your mods must match the host's exactly.** The number after `build.` is what matters. Press **F8** in the game (or click both thumbsticks on a controller) to open the Mod Master menu, which lists every pack mod with its build number. If yours and the host's are different, update (below).

---

## Updating (whenever afterian changes a mod)

afterian's mods change often, sometimes several times a day. Before you play together, ask the host if the mods changed. If they did:

1. Close the game.
2. In the **Mods** folder, delete the folders of the mods that changed (or all seven, to be safe). Leave `ConsoleCommands` and `SaveBackup`.
3. Do steps 3 and 4 again: download the new files from the same page, rename the `.mod` files, and drag the folders into Mods.

Deleting a mod's folder also resets that mod's own settings, so set them again if you changed any.

The host's game should be restarted too, so both of you start on the same builds.

---

## If something goes wrong

- **The game starts without mods (no black SMAPI window):** the Launch Options from step 1.5 are missing. Add them again, or run the SMAPI installer again.
- **SMAPI says a mod is installed twice / "duplicate mod":** an old copy of that mod is still in Mods (sometimes inside a folder like `StardewMeow-test`). Delete the old one.
- **SMAPI says "needs a newer version of SMAPI":** download SMAPI from smapi.io again and run its installer (step 1). Your mods stay.
- **Can't join, or the game says mods don't match:** compare the build numbers in the F8 menu with the host's, and update.
- **Anything else:** send afterian your SMAPI log. Press **Windows key + R**, paste `%appdata%\StardewValley\ErrorLogs` and press **Enter**. The file is **SMAPI-latest.txt**.

---

## Not on Steam friends? Use an invite code

If you're on GOG, or not Steam friends with the host, ask the host for an **invite code** (they find it in the game's **Options** tab, **Show Invite Code**, once the farm is open for co-op). Then pick **Co-op** > **Join** > **Enter Invite Code** and paste it.

---

## Removing the mods

Delete the seven `Stardew...` folders from Mods. To stop using SMAPI too, clear the Steam Launch Options from step 1.5. Your save files are kept either way.
