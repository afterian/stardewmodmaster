# Joining the game from a Windows PC

This is for a friend who just wants to **play** in afterian's modded co-op game. You don't build anything and you don't need any developer tools.

It works like afterian's Steam Decks: you run one setup file once. After that, every time you press **Play** in Steam, the mods update themselves to the newest version first, and then the game starts with them. Your mods always match the host's.

You need:

- **Stardew Valley** on Steam (version 1.6 or newer), started at least once.
- To be **Steam friends** with the host (or get an invite code from them, see the end).
- An **empty cabin** on the host's farm. The host builds that (Robin's shop, or it comes with the farm). Ask them.

---

## 1. Run the setup (once, about 2 minutes)

1. **Download the setup file:** open **[Install-Stardew-ModMaster.bat](https://github.com/afterian/stardewmodmaster/blob/main/deploy/windows/Install-Stardew-ModMaster.bat)** and click the **Download raw file** button (the down-arrow icon at the top right of the file box, next to "Raw" and the copy icon). If your browser warns that the file "isn't commonly downloaded" or "could harm your computer", choose **Keep**.
2. **Close Stardew Valley** if it's open.
3. **Run it:** in your **Downloads** folder, double-click **Install-Stardew-ModMaster.bat**.
   - If Windows says "Windows protected your PC", click **More info** > **Run anyway**. (Or if it asks "Do you want to run this file?", click **Run**.)
4. A window works through 5 steps. It:
   - finds Stardew Valley by itself (if it can't, it asks you to paste the game folder: in Steam right-click Stardew Valley > **Manage** > **Browse local files**, and copy the address bar)
   - installs **SMAPI**, the standard Stardew mod loader, if you don't have it yet
   - installs the auto-updater
   - installs afterian's mods
   - sets Stardew's **Launch Options** in Steam. **Steam closes and reopens by itself** during this; that's expected.
5. When it says **All set!**, press a key to close the window.

If it says **Almost done** instead, it couldn't change Steam's settings by itself. It already copied the line you need: in Steam, right-click **Stardew Valley** > **Properties** > **General** > **Launch Options**, click in the box and press **Ctrl+V**. It looks like this:

```
"C:\Users\<you>\AppData\Local\StardewModMaster-player\launch.bat" %command%
```

You can delete the setup file afterwards. Running it again any time is safe; it refreshes everything and keeps your mod settings.

---

## 2. Play

1. Press **Play** in Steam as usual. A small window says "checking for mod updates" and installs any new versions (a few seconds). Then the game starts, with SMAPI's black console window next to it. Leave both windows open; they close by themselves when you quit the game.
2. In the game: **Co-op** > **Join**. The host's game shows up there once they've opened their farm for co-op (Steam friends see it automatically). Pick it, then pick the empty cabin and make your character.

**Your mods must match the host's.** afterian changes the mods often, sometimes several times a day. The updates happen each time the game *starts*, so if the mods changed since you or the host started playing, both of you quit and start the game again. To compare: press **F8** in the game (or click both thumbsticks on a controller). The Mod Master menu lists every mod of the pack with its build number (for example `0.1.0-build.38`); yours and the host's should be the same.

---

## If something goes wrong

The updater keeps a log: press **Windows key + R**, paste `%LOCALAPPDATA%\StardewModMaster-player\update.log` and press **Enter**.

| What you see | What to do |
|---|---|
| The game starts without mods (no black SMAPI window, no update window) | The Launch Options are missing. Run the setup again. |
| The log says `could not reach GitHub` | No internet, or GitHub is down. The game starts with the mods you already have. |
| The log says `SMAPI not found` | Run the setup again; it reinstalls SMAPI (a game update can remove it). |
| The setup says SMAPI didn't install | Download SMAPI from https://smapi.io, unzip it, double-click **install on Windows.bat** and choose install. Then run the setup again. |
| Can't join, or mods don't match | Both of you quit and start the game again, then compare the build numbers in the F8 menu. |
| Anything else | Send afterian `update.log` (above) and your SMAPI log: **Windows key + R**, paste `%appdata%\StardewValley\ErrorLogs`, **Enter**, file **SMAPI-latest.txt**. |

- **Pause updates** (stay on the mods you have): open `%LOCALAPPDATA%\StardewModMaster-player\config.json` in Notepad and change `"AutoUpdate": true` to `"AutoUpdate": false`.
- **Your other mods:** you can add your own SMAPI mods to the game's `Mods` folder as usual. The updater only touches afterian's mods (the `Stardew...` folders), and keeps each one's settings (`config.json`).
- The setup keeps a backup of Steam's settings file next to it, as `localconfig.vdf.stardew-modmaster.bak`.

---

## Not on Steam friends? Use an invite code

If you're not Steam friends with the host, ask them for an **invite code** (they find it in the game's **Options** tab, **Show Invite Code**, once the farm is open for co-op). Then pick **Co-op** > **Join** > **Enter Invite Code** and paste it.

---

## Removing it

1. In Steam: right-click **Stardew Valley** > **Properties** > **General**, and empty the **Launch Options** box.
2. Delete the folder `%LOCALAPPDATA%\StardewModMaster-player` (paste that into the File Explorer address bar).
3. Delete the `Stardew...` folders from the game's `Mods` folder (Steam: right-click Stardew Valley > **Manage** > **Browse local files**).

Your save files are kept either way.
