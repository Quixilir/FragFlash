<div align="center">

<img src="FragFlash/Assets/logo.png" width="96" alt="FragFlash logo">

# FragFlash

**Your own pictures, sounds and music for every kill, MVP and round in Counter-Strike 2.**

![Home page](docs/home.png)

</div>

FragFlash shows a picture from your folder when you get a kill, plays a sound, and lets it fade away. It also plays custom music kits, which it can make from a single song. It is free, open source, and one portable `.exe` for Windows 10 and 11.

## Features

**Kill overlay**

- Pictures and animated GIFs for kills, headshots, knife kills, streaks (2K, 3K, 4K, ace) and single weapons
- Rare pictures with a chance you choose
- Pictures and sounds for death, MVP, round won, round lost and assists
- Size, position, opacity, timing, animation and text
- A separate sound for each kind of kill, with a pitch that rises during a streak
- Cut a sound out of a YouTube video: paste the link, drag to choose the part, listen, done
- **Advanced mode** with own sounds for every gun, knife and grenade, and for headshots and streaks with it
- Low health glow, today's stats on screen, and hiding while you are flashed
- Several profiles, which can belong to a music kit and be shared as a ZIP

**Music kits**

- Make a complete kit from one song. FragFlash measures its loudness, then gives the drop to your MVP and calm parts to freeze time.
- Paste a YouTube link, or a Spotify link to find the same song on YouTube
- Several tracks per event, each with its own start, length and volume
- Smooth crossfades, and quieter music while you are alive if you want it
- **MVP music by kills**, if you want it: different music for an MVP with 1, 2, 3, 4 kills or an ace
- Import and export as ZIP. Kits exported from CS-Jukebox V2 work too.
- **Teammates can hear your MVP music**, if you want it: FragFlash mixes it with your microphone, so you can keep talking. See [below](#let-teammates-hear-your-mvp-music).
- **Community** page with original and free-to-use kits, each approved before it appears
- **Kits from Reddit** opens the community page [r/CSJukeboxV2Kits](https://www.reddit.com/r/CSJukeboxV2Kits) in your browser. Download a kit there, and FragFlash notices the ZIP in your Downloads folder and offers to import it.

Everything can be switched on or off.

![Kill overlay page](docs/overlay.png)
![Advanced mode with sounds per weapon](docs/advanced.png)
![Kit creator page](docs/creator.png)

## Getting started

1. Get `FragFlash.exe` from [Releases](https://github.com/Quixilir/FragFlash/releases), or build it yourself as described below. Put it in its own folder.
2. Start it. It finds CS2 and adds one configuration file. Restart CS2 if it was open.
3. In CS2, set the display mode to **Fullscreen Windowed**. Nothing can appear above exclusive fullscreen.
4. On the **Kill overlay** page, choose a folder with pictures and press a **Test** button.
5. For music, open **Kit creator** and drop in a song. Turn off the game's own music in the CS2 audio settings.

Windows may warn about an unknown publisher, because the program is not signed.

### Special pictures

Put pictures in these optional subfolders. **Create the subfolders** makes them for you.

| Subfolder | Used for |
| :--- | :--- |
| `2k`, `3k`, `4k`, `ace` | Streaks |
| `knife`, `headshot` | Knife kills and headshots |
| `awp`, `deagle`, `ak47`, ... | Kills with that weapon |
| `rare` | A small chance on any kill |
| `death`, `mvp`, `win`, `loss`, `assist` | Those moments |

If several fit, the order is: rare, streak, knife, weapon, headshot, main pictures.

### Let teammates hear your MVP music

This is off until you switch it on. All other music and sounds stay with you.

1. Install [VB-CABLE](https://vb-audio.com/Cable/), a free virtual microphone, and restart Windows.
2. In FragFlash, open **Settings** and switch on **Let teammates hear my MVP music**. Choose your real microphone if the standard one is wrong.
3. In CS2, open the audio settings and choose **CABLE Output** as the voice input device.

FragFlash holds your talk key while your MVP music plays. The default is Mouse 4, as in CS2, and you can choose another. If your microphone is always on in CS2, switch this off.

- While FragFlash is closed, the virtual microphone is silent. Choose your real microphone in CS2 again if you play without FragFlash.
- If you hear yourself, open the Windows sound settings for CABLE Output and turn off **Listen to this device**.
- Keep the music low. Players can mute or report you for loud music.

### Share a kit with the community

1. On the **Music kits** page, save your kit as a ZIP.
2. On the **Community** page, press **Share a kit** and fill in the form on GitHub. The form and the ZIP are public.
3. The ZIP is checked automatically. The kit appears in FragFlash after the owner of this project has approved it.

Only share music you made yourself, or music whose license lets you share it. Songs from games, films, artists or YouTube are not accepted. If a kit uses your work without permission, press the flag on it in FragFlash, or [report it here](https://github.com/Quixilir/FragFlash/issues/new?template=report-kit.yml), and it will be removed.

<details>
<summary>For the owner: approving and removing kits</summary>

Each submission gets a comment with the result of the check. Listen to every track and check the license, then answer with the `/approve CODE` line from that comment. The code belongs to that exact version, so a kit that is edited later needs a new approval. To refuse a kit, close the issue.

To take a kit down, answer `/remove` in its issue, or `/remove kit-id` in a report. Copies that people already added stay with them. Only the owner can use these commands. Published kits are on the `community` branch, which keeps no history.

</details>

## Is it safe?

FragFlash uses [Game State Integration](https://developer.valvesoftware.com/wiki/Counter-Strike:_Global_Offensive_Game_State_Integration), Valve's official way for the game to report what is happening. It never reads or changes the game's memory or files, apart from adding its configuration file. The overlay is a separate see-through window that cannot take focus, clicks or keys.

If you let teammates hear your MVP music, FragFlash also presses your talk key, through the normal Windows input functions and only while CS2 is the active window. Anti-cheats outside of Valve servers, such as FACEIT, may not like programs that press keys, so switch that part off there. Your microphone is only opened while this feature is on, and nothing is recorded or sent anywhere except to the virtual microphone.

This describes how it works. Valve does not review or endorse it.

## Good to know

- CS2 does not say which weapon made a kill, so pictures and sounds per weapon go by the weapon in your hand. A grenade that kills after you switched to a gun counts as that gun.
- CS2 only sends the exact round clock to spectators. The 10 second warnings are timed by FragFlash and can be slightly off.
- The first link import asks before it downloads [yt-dlp](https://github.com/yt-dlp/yt-dlp) and [Deno](https://github.com/denoland/deno) from their official releases, and checks their checksums. Only use songs you are allowed to download.
- Settings, kits and `debug_log.txt` are kept beside the program.

## Building

Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then run:

```
dotnet publish FragFlash/FragFlash.csproj -c Release
```

The result is `FragFlash/bin/Release/net8.0-windows/win-x64/publish/FragFlash.exe`.

## Credits

- **Inspired by [ChickBeat](https://github.com/TYFALY/ChickBeat)** by [TYFALY](https://github.com/TYFALY). The interface style, kits from one song, link import and several other ideas come from there. ChickBeat is closed source, so FragFlash contains none of its code.
- **Based on [CS-Jukebox V2](https://github.com/TYFALY/CS-Jukebox-V2)** by TYFALY and its contributors, including [alextmsv](https://github.com/alextmsv), under the GPLv3. FragFlash began in December 2026 as a modified version of it: the kill overlay was added, and the interface, music player, kit storage and music logic were rewritten.
- [CSGSI](https://github.com/rakijah/CSGSI) by rakijah, with CS2 updates by [TimosCodd](https://github.com/TimosCodd)
- [NAudio](https://github.com/naudio/NAudio) and [Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json)

## License

[GNU General Public License v3.0](LICENSE). Counter-Strike and CS2 are trademarks of Valve Corporation. FragFlash is not affiliated with Valve.
