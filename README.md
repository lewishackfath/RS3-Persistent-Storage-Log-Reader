# RS3 Persistent Storage Log Reader

Use this standalone tool to collect a support report for **BetterUI - Grim Gem and Portal**. It reads saved plugin diagnostics and recent RuneScape and Jagex Launcher logs on your computer. It runs outside the game. Nothing uploads automatically.

## Make a report

1. Note the time, time zone, last action and affected window. Quit RuneScape and the Jagex Launcher. If the client already crashed, leave it closed.
2. On GitHub, select **Code → Download ZIP**, then extract the whole ZIP. Keep the files together. If you received a platform ZIP, extract that instead.
3. Open the extracted folder and double-click the file for your computer.

| System | File to open | Report location |
| --- | --- | --- |
| Windows 10 or 11 | **Export RS3 Logs.cmd** | `%USERPROFILE%\RS3 Log Reports` |
| macOS | **Export RS3 Logs.command** | `~/RS3 Log Reports` |

The reader opens a new dated folder in Explorer or Finder. You can also paste the location above into the Explorer address bar or Finder's **Go → Go to Folder**. Each run keeps earlier reports.

## What to send

**Start with `BetterUI.txt`.** Open it in Notepad or TextEdit. It lists the saved warnings and errors for each client, or explains why none were found. A tick is a counter inside the client. It is not the time of day.

Send the relevant entries privately to **support@hitmedia.com.au** with the time, what happened, your operating system, the plugin version and whether you used the live or beta client.

**Review `Jagex-review.txt` separately.** This file contains filtered excerpts of recent logs. Filters can miss names, identifiers and other personal information. Only send relevant lines if needed, after removing anything sensitive. Never post raw logs publicly, send a database, or share account details, tokens or login codes. Delete the reports when finished.

## Missing results

- A crash can stop the client before it saves the last error. Session-only records and cleared history cannot be recovered. An empty plugin report can still have a useful companion log.
- For a read error, quit the game and retry once. Do not delete or edit `PluginData.db`. If the reader cannot run, use the BetterUI sidebar to read the warning or error code.
- Windows uses Windows PowerShell, the .NET Framework and the Windows SQLite library. macOS uses `/usr/bin/perl` and `/usr/bin/sqlite3`. These scripts are unsigned. If your device blocks them, keep your security settings and report the error instead.
- For a nonstandard installation, set the environment variable `RS3_JAGEX_ROOT` to the absolute path of the **Jagex** folder containing `RuneScape` or `RuneScape-BETA` and run the launcher from that shell.

## Scope and privacy

The reader opens `RuneScape/plugins/PluginData.db` and its beta equivalent read-only under `%ProgramData%\Jagex` on Windows or `~/Jagex` on Mac. It checks the `diagnostics.v1` key and requires the BetterUI tag, a recognised operation and an exact description from `messages.txt`. It does not export the database, other plugins' settings, saved tasks or character keys.

The second report covers **up to 20 recent text logs**, newest first, modified in the last **72 hours**. It reads the last **128 KiB** of each candidate and skips partial initial lines. File times are UTC. An excerpt can contain older events. The reader looks for `.log` and numbered rotations, and for `.txt` files inside log folders. It searches up to 12 levels inside the following locations.

- **Windows** checks Jagex and RuneScape folders in ProgramData, Local and Roaming AppData, and Program Files, plus the user's Jagex folder. This includes `%LOCALAPPDATA%\Jagex Launcher\logs`.
- **macOS** checks the user's Jagex folder and Jagex and RuneScape folders in Library/Logs and Library/Application Support. This includes `~/Library/Application Support/Jagex Launcher/logs`.

The reader skips links, common browser caches, files with sensitive names and binary data containing null bytes. It drops long lines, non-ASCII text and lines matching common private fields, network addresses and user paths. See `filters.txt` for the exact rules. The reports omit source filenames and full paths. System crash dumps and macOS diagnostic reports are outside the search.

This is an independent support utility. Do not put it in the RuneScape plugins folder.
