[简体中文](README.md) · **English**

# Sift

Find build caches, duplicate media, and temporary files in your Codex workspaces on Windows. Review the paths and sizes, then move the files you choose to the Windows Recycle Bin.

[Download Sift.exe for Windows x64](https://github.com/Yindfeng/Sift/releases/latest/download/Sift.exe) · [Release notes and SHA-256 checksum](https://github.com/Yindfeng/Sift/releases/latest) · [Watch the demo](#demo)

<img src="docs/main.png" width="770" alt="Sift shows disk usage by date and drive on the left and a checklist of files on the right">

## Your first cleanup

Sift runs on **Windows 10 and 11 x64**. Double-click `Sift.exe` to start. The .NET runtime is included. The interface is in Simplified Chinese, and the screenshots and demo use sample data.

1. Open the gear menu and select **扫描位置** (Scan locations). Check the workspace and cache folders. If you add a location, click **保存** (Save).
2. On the main screen, clear **忽略保留期** (Ignore retention periods) if you want to exclude recent work. This option starts out checked for manual scans. Sift remembers your choice.
3. Use **全部** (All) to filter by file type. Hover over an item to see its full path. Sift preselects some items, so uncheck anything you want to keep.
4. Click **移入回收站** (Move to Recycle Bin). Review the counts and sizes by category, then confirm.

> [!IMPORTANT]
> Files in the Recycle Bin still take up disk space. You can restore them from there if you change your mind. Sift never empties the bin.

## Demo

https://github.com/user-attachments/assets/1e3f6978-c80b-4d0d-a33f-2b1821f5dd88

## What can I remove?

After a video edit, you might have two identical sets of extracted frames and a single WAV file. Sift can verify the duplicate frames and keep one set. It may also flag the WAV file based on its name, folder, or a script that generated it. **Temporary media can be your only copy.** Check what your project still uses before selecting it.

Under **清理类型** (Cleanup categories), **识别** controls what appears in scan results. **每周** includes a category in scheduled cleanup. A dash means the category requires manual review.

| Category | Eligible for weekly cleanup | Manual only |
| --- | --- | --- |
| Development | npm and webpack caches, Python bytecode | `node_modules` with a project manifest and lockfile |
| Codex | Tool and plugin indexes, web, code, and graphics caches | — |
| Media | Verified copies of frame sequences and transcription audio, FFmpeg logs and related files | Single frame sequences, temporary images and audio, intermediate videos |
| Other files | — | Archives that match their extracted files, duplicate models and other duplicates, download fragments |

<img src="docs/rules.png" width="770" alt="Separate checkboxes for detecting files and including them in weekly cleanup">

Sift compares file sizes and SHA-256 hashes to identify duplicate models and other duplicate files. It keeps one copy, but a project may depend on a specific path. If you remove `node_modules`, you'll need to reinstall the dependencies.

## If you moved a workspace or cache

Open **扫描位置** (Scan locations). If a directory junction on drive C points to drive D, the arrow shows where the files actually live. Sift counts that location once. An independent copy on drive C counts separately.

<img src="docs/locations.png" width="770" alt="A directory junction on drive C points to the actual cache folder on drive D">

- **工作区** (Workspace) looks in `Documents\Codex` and `%USERPROFILE%\.codex\workspaces` by default. For a custom workspace, add the folder **above** the date folders. Sift looks for `YYYY-MM-DD\<conversation>\work` on each scan.
- **缓存位置** (Cache location) lets you add a cache root if Sift can't find it through `CODEX_HOME`, `%USERPROFILE%\.codex\cache`, or the usual Codex desktop locations. Sift scans local fixed drives only.
- **完整文件** (Complete file) lets you add a reference file for download fragments. Enable **下载分片** on the main screen to compare each fragment with the corresponding bytes in the complete file. Sift only reads the reference file.

## Reading the results

The left panel shows total disk usage for the scanned folders. **待清理** shows all eligible items under the current filter. The button at the bottom shows how much you've selected.

- **Missing app caches?** While Codex is running, Sift counts its app caches but excludes them from cleanup. Save your work, exit Codex completely, and press `F5` in Sift to rescan.
- **Nothing eligible?** Check the category switches and retention periods. When retention applies, both the workspace date and the most recent change in the work folder matter.
- **Still scanning?** You can review the last completed results during a refresh. Sift rechecks selected items before moving them and skips items that have changed or are in use.
- **Need to stop?** Click the square stop button or press `Esc` on the main screen. A move already handed to Windows may finish. Press `F5` to refresh the list.

The title bar shows progress. For example, `核验 3/12  node_modules · 4,096/10,715` means Sift is checking the third of 12 items and has verified 4,096 of 10,715 files in that folder. Hover for the full path.

## Weekly cleanup

Weekly cleanup and startup at sign-in are off by default. Under **通用** (General), turn on **每周清理** (Weekly cleanup), choose a day and local time, then click **保存** (Save).

<img src="docs/schedule.png" width="770" alt="General settings with a Sunday 8 PM schedule, retention periods, and startup options">

By default, the weekly task covers npm and webpack caches and verified copies of frame sequences and transcription audio. It respects the retention periods even if you ignore them during manual scans. The defaults are 7 days for caches and 14 days for media.

Windows Task Scheduler runs the task even after you exit Sift. To pause it, turn off **每周清理** and save. Minimizing keeps Sift on the taskbar. If the tray icon is enabled, click it to restore the window or right-click it and select **退出 Sift** to quit.

## Local data and updates

Sift scans locally and skips chat history, archived sessions, credentials, generated image libraries, visualizations, and each conversation's `outputs` folder. Keep source material outside `work` or in clearly named folders such as `inputs`, `originals`, or `素材`.

Sift stores settings, window size, cleanup history, and a scan preview in `%LOCALAPPDATA%\Sift`. The preview (`preview-v1.json`) contains paths, file metadata, and hashes. You can delete it after quitting Sift. Weekly scans and final verification read directly from disk.

- **To update**, wait for cleanup to finish, quit Sift, and replace `Sift.exe`. If you enabled weekly cleanup or startup at sign-in, also replace `%LOCALAPPDATA%\Sift\Sift.exe` if it's a separate copy. Keep your settings and history.
- **To uninstall**, turn off weekly cleanup and **开机自启动** (Start at sign-in), save, and quit Sift before removing the executable and any local data you no longer need.

## Build from source

Install the .NET 10 SDK on Windows and run this command from the repository root.

```powershell
dotnet publish src/Sift.csproj -c Release -o artifacts
```

The self-contained executable is `artifacts\Sift.exe`. Debug builds also support `--test` for detection rules and Recycle Bin operations and `--test-window` for UI behavior. Run these tests in an empty working directory. They create sample files and logs and exercise the Windows Recycle Bin.

## Report a problem

If an item looks out of place, leave it unchecked. [Open an issue](https://github.com/Yindfeng/Sift/issues) with the Sift version, category, and what you expected to see. Remove personal paths and filenames from screenshots before posting.
