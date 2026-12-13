# Diadem Explorer

A Dalamud plugin (API 15) for the Diadem and the Ishgardian Restoration: it tracks every achievement that can
still be earned, plans what to gather for each gatherer, runs the Diadem for you, and turns materials in at the
Firmament.

## Install (XIVLauncher custom repository)

1. In game, type `/xlsettings` → **Experimental** → **Custom Plugin Repositories**.
2. Paste this URL, tick **Enabled**, and press **Save**:

   ```
   https://raw.githubusercontent.com/mawinc/DiademExplorer/main/repo.json
   ```
3. Open `/xlplugins`, search for **Diadem Explorer**, and install it.
4. `/diadem` (or `/dex`) opens the window.

### Required plugins

- **GatherBuddy Reborn**: does the gathering. Diadem Explorer tells it what to gather each run through its API.
- **vnavmesh**: movement in the Firmament.
- Optional: **AutoHook** (Fisher). Diadem Explorer advances NPC dialogue and answers the entry prompts itself.
- The **Requirements** page in the plugin shows all of this, plus GatherBuddy's Diadem options, with fix buttons.

## What it does

- **Achievements.** All ~99 Diadem / Ishgardian Restoration achievements that can still be earned, sorted by class.
  The ones that can't be earned anymore (the Heavensward Diadem, finished rankings) are left out.
  "Sync achievements" reads completion and progress from your character; skyward-score achievements show your
  score as read from Flotpassant's window.
- **Gathering plan.** Each run, GatherBuddy gets the current job's best items: the Grade 4 materials worth the most
  skyward points, artisanal fish for Fisher, Grade 2/3 items while "The Height of ..." / "... of a Feather" are
  targeted, and clouded nodes while "Unclouded" / "Dauntless Treader" are targeted.
- **Runs.** Enters the Diadem from Aurvael, swaps gearsets by job rotation, and goes round again when the instance ends.
- **Turn-in.** Walks to Flotpassant and turns in every job's full batches by talking to the game's inspection agent
  directly (Auto-submit, Request Inspection, tab changes) instead of clicking the window: about 2 seconds for two jobs.
  Falls back to clicking the buttons if that ever stops working.
- **Breaks (optional).** After 30 min to 2 h of gathering (slider), stops, leaves, turns in, rests 15 to 30 min (slider),
  then carries on by itself.
- **Weather.** Current weather with time left; hover for the next weathers with real-world times. The Diadem picks its
  own (umbral) weather, so there only the change times are shown.
- **GatherBuddy options.** Switches on GatherBuddy's Diadem auto-aethercannon (for "Force of Nature") and windmire
  jumps when a run starts.
- **Live game state.** Exact instance timer, weather (umbral weather highlighted), Skybuilders' Scrips,
  aetheromatic auger charges, and a "Leave Diadem" button, read straight from the game.

## Build from source

```
dotnet build DiademExplorer\DiademExplorer.csproj -c Release
```

Needs the .NET SDK and Dalamud's dev files (installed by XIVLauncher). Output goes to
`DiademExplorer\bin\Release\`; `DiademExplorer\latest.zip` is the packaged plugin.

## Releasing a new version

1. Bump `<Version>` in `DiademExplorer\DiademExplorer.csproj`.
2. Run `.\release.ps1 -Notes "What changed"`.

It builds the plugin, uploads `latest.zip` to a GitHub release, and updates `repo.json`, so everyone using the
custom repository gets the update.

## License

MIT: free to use, copy, modify and share. See [LICENSE](LICENSE).

## Disclaimer

Automation plugins are against Square Enix's terms of service. Use at your own risk.
