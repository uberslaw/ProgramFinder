<!--
The in-app help. This file is the only place the help text lives. It is built into
ProgramFinder.Core and shown by the Help window.

How to edit it:
  # Name            starts a section in the topic list
  ## Title          starts a topic
  keywords: a, b    optional, on the line straight after a title. Extra words the search box matches.
  ### Heading       a small heading inside a topic
  1. Text           a numbered step
  - Text            a bullet
  Anything else is a paragraph. Keep each paragraph, step or bullet on one line. A blank line ends a paragraph.

  **Name**          something the user can see and click or read in the app: a button, a menu item, a tick box,
                    a column heading. Write it exactly as it appears. A test fails if no such name exists in the app.
  `text`            text to type or text the app prints: a reason code, a file name, a command, a status line.
  {version}         the app version. {dataFolder} is the data folder on this PC.

Tests in tests/ProgramFinder.Tests/HelpTests.cs check this file against the code. Every statement here must be
true of the code. If behaviour changes, change the topic in the same commit.
-->

# How To

## Scan a folder or share
keywords: start, begin, network, unc, drive, browse, single file

A scan lists every program file under a folder and reads version details from each one. Files are only read. Nothing is installed, launched or changed, and nothing is written to the folder you scan.

1. Type or paste the folder into the box at the top, for example `\\server\share\Software` or `D:\Software`. Or click **Browse** and pick it.
2. Tick the file types you want. See "Choose file types and the Read signers option".
3. Click **Scan**, or press Enter while the folder box has the cursor.
4. Watch the lines under the tick boxes. They show how far the scan has got. See "What the progress display shows".
5. During step 1 the list stays empty. Rows appear in the list once step 2 starts reading files, in small batches, and each row is the finished record with its version, confidence, notes and reasons. You can filter, select and export them before the scan finishes.
6. When the scan ends the second line reads `Scan finished.` followed by how many top level folders were finished.

You can also type the full path of one file instead of a folder. The app then reads just that file.

On a network share, use the account that can see the share. If the app runs as administrator, mapped drive letters such as `Z:` are often hidden from it. Type the `\\server\share` path instead.

Starting a new scan replaces the scan the app saved last time and clears the rows from the previous scan. If you still want to resume an unfinished scan, do that first.

## Choose file types and the Read signers option
keywords: exe, msi, msp, msix, appx, tick box, checkbox, signature, faster

The tick boxes under the folder box decide which files the scan looks for. They can only be changed while no scan is running.

- **EXE**: program and setup files ending in `.exe`.
- **MSI**: Windows Installer packages ending in `.msi`.
- **MSP**: Windows Installer patches ending in `.msp`.
- **MSIX / APPX**: app packages ending in `.msix`, `.appx`, `.msixbundle` or `.appxbundle`.

At least one must be ticked. If none is, clicking **Scan** shows `Choose at least one file type.`

**Read signers** makes the scan read the digital signature stored inside each EXE, MSI and MSP file, so the list can show who signed it. This is an extra read of every file, so the scan takes longer. Untick it for a faster pass when you only need versions. With it unticked the detail pane shows no **Signer** and no **Signed** line, and a file with no company name in its own details has no publisher.

The app remembers the folder and these choices the next time it starts.

## Pause, resume, or cancel a scan
keywords: stop, hold, continue, paused

1. Click **Pause** to hold the scan. Files that are already being read finish first, so a few more rows can still arrive. Rows already in the list stay there and can still be filtered. The word **Paused** appears beside the elapsed time, the clock stops, and the time estimate stays as it was.
2. Click **Resume** to carry on from the same place.
3. Click **Cancel** to stop for good. Cancel also works while the scan is paused.

After **Cancel** the rows read so far stay in the list and can be filtered and exported. The second status line reads `Scan cancelled.` followed by how many top level folders were finished.

A cancelled scan is kept as an unfinished scan. You can carry it on later with **File** > **Resume unfinished scan**, until you start a new scan.

## Resume an unfinished scan after the app was closed
keywords: crash, closed, power, restart, interrupted, continue

The app saves a scan while it runs, so a scan that was cancelled, or cut off because the app or the PC closed, can be carried on instead of started again.

1. Start Program Finder. If the last scan was cancelled or cut off, a box says `A scan of ... was interrupted` and how far it got.
2. Click **Resume** to carry on. Click **Load saved files** to just look at what was saved. Click **Not now** to do neither.
3. If the box does not appear, open **File** > **Resume unfinished scan**. The menu item is greyed out when there is no unfinished scan.

The box says which step the scan stopped in:

- `It stopped in step 1 of 2, listing files.` It then says how many top level folders are already listed. On a local drive each directory already listed in those folders is listed again by names and attributes. On a network share a listed directory is listed again only when its modified time has changed, including a subfolder that held no program file. The folder that was being listed carries on from the last save.
- `It stopped in step 2 of 2, reading version info.` It then says how many files are already read and how many top level folders were finished.
- `It stopped before the top level folders had been counted`. The scan had only just started, so a resume lists the scan folder from the beginning.

A resumed scan uses the folder, the file types and the **Read signers** choice of the saved scan, not what is on screen. Files that were already saved are not read again, and their rows are in the list as soon as the resume starts. While the saved folders are checked, the first status line shows the real top level folder count. The second line shows how far the check has got, for example `Checking 12 of 564 top level folders`. The time estimate reads `The time estimate starts after this check.` until that check ends.

Clicking **Scan** does not carry a scan on. It starts again from the beginning. While an unfinished scan is saved the app asks before it does that. See "When the saved scan is written and when it is replaced".

A saved scan written by an older version of Program Finder can be resumed in a newer one. See "Update Program Finder during a scan".

If you tick **Don't ask again** in that box, the app stops asking at start-up. Use the **File** menu instead. See "Settings" for how to get the question back.

## Update Program Finder during a scan
keywords: update, upgrade, new version, newer build, install, replace, close, force, kill, task manager, mid-scan, half way

A scan does not have to finish before Program Finder is replaced with a newer version. The saved scan is kept in the data folder, not beside the program, and a newer version reads a saved scan that an older one wrote.

1. Close Program Finder, or let the tool that installs the update close it. There is no need to click **Cancel** or **Pause** first.
2. Install the newer version.
3. Start it. When the box says `A scan of ... was interrupted`, click **Resume**. If no box appears, open **File** > **Resume unfinished scan**.

Do not use **Scan** to carry on. **Scan** starts again from the beginning. While an unfinished scan is saved the app asks first: **Resume saved scan** carries the saved scan on, **Start new scan** replaces it, and **Cancel** does neither.

What is done again after the resume depends on the step the scan was in:

- Step 1, listing files: listing carries on from the last save inside the top level folder that was being listed. A hard stop loses at most a few seconds of listing. On a local drive each directory already listed is listed again by names and attributes. On a network share a listed directory is listed again only when its modified time has changed, including a subfolder that held no program file.
- Step 2, reading version info: the files that were being read at that instant are read again. That is seven files at most. Every file whose row had reached the list is kept and is not read again.

This is the same whether the window was closed or the program was ended by force, for example from Task Manager, by an installer that did not wait, or by a power cut. Each row is written to disk as soon as its file has been read, so ending the program by force does not lose rows that were already in the list.

The counts of subfolders and files are worked out from the folders that were listed in full. A saved scan from an older version that was cancelled in step 1 could hold counts that were too high. They are put right when it is loaded.

Close the older version before you resume in the newer one. Only one Program Finder window at a time can write the saved scan. See "When a scan can and cannot be resumed".

## Load a previous scan or a scan file
keywords: open, json, pack, last scan, saved

There are two things you can load.

### The last scan this PC ran

1. Open **File** > **Load previous scan**.
2. The list fills with the files of the last scan the app saved, whether it finished or not.

If that scan did not finish, the status line says so and shows how many top level folders were finished. Use **File** > **Resume unfinished scan** to carry it on.

When the app starts and the last scan did finish, a box asks `Load the last scan of ...?`. Click **Load** to show it, or **Not now** to start with an empty list.

### A scan file exported earlier

1. Click **Load scan**, or open **File** > **Load scan file...**.
2. Pick a `.json` file that was written with **Export AI pack**, or by a command line scan.

A scan file holds only the rows that were exported. If a filter was in use when it was written, the rows the filter hid are not in the file.

A loaded scan can be filtered, read and exported like a fresh one. Loading cannot be done while a scan is running.

## Compare two scans
keywords: difference, diff, added, missing, changed, earlier, later

Comparing shows what changed on a share between two scans. It works on two scan files written with **Export AI pack**.

1. Click **Compare scans**.
2. Pick the earlier scan file, then the later one.
3. Three buttons appear above the list: **Added**, **Missing** and **Changed**, each with a count.
4. Click a button to show that group. A **Change** column appears at the left of the list.

- **Added**: files that are in the later scan and not in the earlier one.
- **Missing**: files that were in the earlier scan and are not in the later one. These rows come from the earlier file.
- **Changed**: files in both scans whose size, modified date or chosen version differs. The **Change** column reads `Changed 1.2 to 1.3` when the version differs, and `Changed` when only the size or date does. These rows come from the later file.

Files are matched by their full path, ignoring upper and lower case. A file that was moved or renamed therefore shows once under **Missing** and once under **Added**.

Use scan files that were exported with the filter box empty. Rows left out of either file look added or missing.

The compare view ends when you load a scan or start a new one.

## Filter the list
keywords: search, find, reason code, flagged, ctrl+f, sort

The filter box sits above the list and reads `Filter by name, publisher, version, or path` when empty. Press Ctrl+F to jump to it.

1. Type any part of what you are looking for. Upper and lower case do not matter.
2. The list shows only rows that contain that text. Clear the box to see everything again.

The text is looked for in the program name, the file name, the path, the publisher, the version, the product name, the signer, the **Notes** column, and in the compare view the **Change** column.

### Filter by reason code

Every flag and every Info note has a short code. Type a code to see the rows that carry it. For example `low-confidence` shows every version that is only a guess, and `file-name-differs` shows every file whose name states a different version from its own details. The codes are listed in "Reason codes that flag a program" and "Reason codes shown as Info notes".

There is no single filter for every flagged row. Flagged rows have an amber background, and the line at the bottom of the window counts them.

The filter also applies to rows that arrive while a scan is running, including a reason code. A new row that matches appears, and a row that does not match stays out. Clear the box to see every row read so far.

While a scan is running and no column heading has been clicked, each new row is added at the bottom of the list. Click a column heading to sort by that column. That sort is kept as more rows arrive, and it is kept when the scan ends. If you have not sorted, the finished list is sorted by path.

The line at the bottom of the window counts the rows in the list. While a scan is running it is a running figure: `1,204 programs so far · 80 need a closer look`, or `320 shown of 1,204 so far · 80 need a closer look` when a filter is in use. When the scan ends the words `so far` go away.

The filter also decides what gets exported. See "Why the export holds only the rows shown".

## Read the detail pane
keywords: right side, evidence, facts, selected, brief

Click a row. The pane on the right shows everything the app found for that file.

1. At the top: the program name, the chosen version in large type, then the confidence level and the source the version came from.
2. **Needs a closer look**: an amber box that appears only on flagged programs. It gives each reason in a full sentence.
3. The facts list: path, folder, file, kind, role, size, modified date, product, description, publisher, company, signer, whether it is signed, product version, file version, architecture, download URL, zone, product code, upgrade code, package identity, language and any read error. A line is left out when the file has no value for it.
4. **Version evidence**: every version candidate the app found, strongest first, with its source and confidence.
5. **Differences between sources**: sources that state a different version from the chosen one. These are for information and do not put the version in doubt.
6. **AI brief**: the same details as plain text, written for pasting into an AI assistant.

**Copy AI brief** copies that text. **Copy JSON** copies the whole record for this one program in the same form the AI pack uses.

The product version and file version lines show the text exactly as it is stored in the file. The large version at the top is tidied into numbers. See "A version looks wrong or cut short".

Hover over a cell in the **Notes** column to see every reason for that row in full.

## Export an AI pack or a CSV
keywords: save, json, spreadsheet, excel, write, file

An AI pack is a JSON file that holds every detail of every row, with notes that tell an AI assistant how to read it. A CSV is a spreadsheet with one line per program.

Both exports write only the rows the list is showing. Clear the filter box first if you want everything.

1. Filter the list if you want only some rows, or clear the filter box for all of them.
2. Click **Export AI pack** or **Export CSV**. The pack can also be written from **File** > **Export AI pack**.
3. Choose where to save. The suggested name is `program-finder-` followed by the date and time.
4. The app writes the file, reads it back to check it, and then shows `Wrote ... programs to ...` with `Disk check passed.` For a CSV it shows `Header check passed.`

You can export while a scan is still running, once at least one row is in the list. The file then holds the files read so far, and an AI pack is marked as in progress.

An AI pack also says what the scan left out. `discoveryErrors` lists the folders that could not be read. `skippedEntries` lists the files and folders that were skipped on purpose, each with its `path`, its `kind` (file or folder), a `code`, a `reason` in words and, for a link, the `target` it points to. In a pack written during a scan, both lists are as they stood when the last top level folder was listed. A CSV has no place for either list. See "Why some folders and files are skipped".

The CSV has these columns: `fileName`, `relativePath`, `fullPath`, `displayName`, `productName`, `publisher`, `bestVersion`, `bestVersionSource`, `bestVersionConfidence`, `versionDisagreement`, `versionNotes`, `fileVersion`, `productVersion`, `kind`, `role`, `architecture`, `isSigned`, `signer`, `downloadUrl`, `sizeBytes`, `modifiedUtc`, `readError`, `searchQueries`, `needsAttention`, `attentionReasonCodes`, `attentionReasons`, `versionDifferenceCodes`, `versionDifferences`. It leaves out the evidence list and the AI brief, so it is much smaller than the pack.

## Hand the pack to an AI
keywords: chatgpt, copilot, assistant, prompt, ask, look up, confirm

The app reads what a file says about itself. It cannot tell whether that version was ever published, or whether a newer one exists. An AI assistant that can search the web can check that, and the pack is written for it.

1. Export the pack. See "Export an AI pack or a CSV".
2. Attach or paste the `.json` file into the AI tool.
3. Ask for what you need. The pack starts with a field called `howToUseWithAi` that explains every other field, so you do not have to.

Questions that work well:

- `For every program where needsAttention is true, search the vendor's site and confirm or correct the version. Give the source address for each.`
- `List each product once with its newest version in this file, and say whether a newer release exists.`
- `Which of these files have a file name that states a different version from the file's own details? Could any be renamed or mislabelled?`

Things to know about the answers:

- `bestVersion` is the app's best candidate, not proof. `bestVersionConfidence` and `attentionReasons` say how far to trust it.
- `searchQueries` are suggested searches, not facts.
- Dates in the pack are file system dates, not release dates. No file hash is calculated.
- Download URLs come from Mark of the Web and have anything after a `?` removed.
- The pack is only as complete as the scan. Programs in a folder named in `discoveryErrors`, or behind an entry in `skippedEntries`, are not in it.

For one program, select its row and use **Copy AI brief** instead of exporting. If the pack is too big for the tool, see "The pack is too large for an AI tool".

## Open a file's location
keywords: explorer, folder, right-click, show in folder

1. Right-click a row in the list.
2. Choose **Open File Location**.

Explorer opens with that file selected. The file is not launched.

If the file has since been moved or the share is not reachable, Explorer opens somewhere else or shows its own error.

## Run a scan from the command line
keywords: cli, script, scheduled, batch, powershell, unattended, switches

The same program can scan without opening a window, which suits a script or a scheduled task. It writes an AI pack and ends.

1. Open a command prompt or PowerShell in the folder that holds `ProgramFinder.exe`.
2. Run `ProgramFinder.exe --scan \\server\share\Software --out C:\Temp\programs.json`
3. Progress is printed line by line. The last lines give the totals and where the pack was written. If folders could not be read, or files or folders were skipped on purpose, one more line says how many.

`--scan` must be the first thing after the program name.

- `--scan` followed by a folder, or one file: what to read.
- `--out` followed by a file name: the AI pack to write. It must be a file, not a folder.
- `--no-signatures`: the same as unticking **Read signers**.
- `--extensions` followed by a list such as `exe,msi`: the file types to look for. The choices are `exe`, `msi`, `msp` and `msix`. Without it, all of them are read.
- `--help`: prints a short summary.

Press Ctrl+C to cancel. The pack is still written, with the files read so far.

The program ends with code 0 when the scan finished, 3 when it was cancelled, 2 when the command or the folder was wrong, and 1 when something unexpected failed.

A command line scan always writes every file it read. It is not saved for resuming, and it does not change the scan saved by the window. It does replace `last-scan.log`.

# How it works

## What the app reads from each kind of file
keywords: exe, msi, msp, msix, appx, metadata, details, safe, run, launch, execute

Files are only opened for reading. The app never runs, installs, unpacks or changes a file, and it does not write anything to the folder it scans.

### Every file

The size, the modified date and the created date. The kind, from the file ending. A role such as Installer, Patch, Uninstaller, Runtime or Update, guessed from the file ending and words in the file name. The names of up to four folders above the file, inside the scan folder. The Mark of the Web, if the file has one.

### EXE

The version details stored in the file by whoever built it: product name, description, company, product version, file version, original file name, internal name, copyright, comments and language. Both versions are read twice, once as text and once as the four numbers Windows stores beside the text. The app also reads the file's header for the architecture (such as x64), whether it is a window or console program, and the build timestamp.

### MSI and MSP

The file is opened read-only through Windows Installer, the part of Windows that handles these files. The app reads the product name, product version, manufacturer, product code, upgrade code and language, and any web addresses the package lists. It also reads the package's summary: title, author, comments, platform and package code. An MSP patch is opened as a patch. A patch often has no product version of its own, and then the version has to come from its name.

### MSIX and APPX

These are zip files. The app opens the zip and reads only the manifest inside, which is the small file that names the package. From it come the package name, version, publisher and architecture. No signer is read for these files.

### What is not read

No file hash is calculated. Nothing inside a setup program is unpacked, so a version that exists only inside the payload is not seen. Files of other types are ignored.

An online-only file is never opened, so a scan does not download anything. It is counted and listed instead. See "Why some folders and files are skipped".

## Where a version can come from and how one is chosen
keywords: evidence, source, score, best version, pick, strongest

One file can state a version in several places, and they do not always agree. The app collects every candidate it can find, gives each a strength, and shows the strongest as the version. All the others are kept and shown under **Version evidence**.

From strongest to weakest:

1. `MSI ProductVersion`: the product version inside an MSI or MSP.
2. `MSIX Identity Version`: the version in an app package's manifest.
3. `PE ProductVersion`: the product version text inside an EXE.
4. `PE product version number`: the four numbers Windows stores beside that text.
5. `PE FileVersion`: the file version text inside an EXE.
6. `PE file version number`: the four numbers beside the file version.
7. `File name`: a dotted version in the file name, such as `1.2.3` in `setup-1.2.3.exe`.
8. `Original file name`: a dotted version in the name the EXE says it was built with.
9. `Folder name`: a dotted version in the name of a folder above the file.
10. `Product name`: a dotted version written inside the product name.
11. `File name number`: a plain number of three to eight digits in the file name, used only when the name has no dotted version.

Two things push a value from the file's own details down the list, below every dotted version found in a name. One is a placeholder value: `1.0.0.0`, `0.0.0.0`, `0.0.0.1` or `1.0.0.1`, which is what build tools write when nobody sets a version. The other is a value that is not a dotted number, such as a year on its own.

When a file name holds more than one dotted version, the one with the most parts is used, and the later one if they have the same number of parts. The others are kept as weaker candidates.

A numbered field is dropped from the list when it says the same as a source that is at least as strong.

The version shown in the **Version** column is the strongest candidate, tidied into numbers. See "A version looks wrong or cut short" for what tidying removes.

## How the program name and publisher are chosen
keywords: display name, program column, publisher column, setup, generic

The **Program** column shows the first of these that the file has: the product name, the description, then the package identity of an app package. A name that is only a general word, such as Setup, Installer or Application, is passed over. When nothing is left, the file name without its ending is used.

The **Publisher** column shows the first of these that the file has: the manufacturer in an MSI or MSP, the publisher name in an app package, the company name in an EXE, then the signer.

## What the confidence level means
keywords: high, medium, low, weak, none, trust

The **Confidence** column says how strong the source of the chosen version is. It describes where the version came from, not whether it is the newest release.

- `high`: the version is the product version stored inside the file: an MSI, MSP, app package or EXE.
- `medium`: it comes from the numbered version fields or the file version of an EXE, or from a dotted version in the file name.
- `low`: it comes from the original file name, a folder name or the product name, or it is a placeholder value.
- `weak`: it is a plain number in the file name, or a value in the file's details that is not a dotted number.
- `none`: no version was found anywhere.

A version with `low` or `weak` confidence is always flagged. `high` and `medium` are not flagged for that reason.

## What "needs a closer look" means
keywords: flag, flagged, amber, attention, notes, info

A program is flagged when the app cannot stand behind the version it shows. The flag is about the version only. It does not mean the file is unsafe, unlicensed or out of date.

A flagged row has an amber background. The **Notes** column starts with the reason in a few words, and the detail pane shows a **Needs a closer look** box with each reason as a full sentence. The line at the bottom of the window counts the flagged programs.

A program is flagged when one or more of these is true:

- part of the file could not be read
- no version was found
- the only version found is a placeholder
- the version is a guess from a name or a folder
- the file has no usable version of its own and the names around it disagree

Sources that simply differ from the chosen version do not flag a program. They appear after the word `Info:` in the **Notes** column and under **Differences between sources** in the detail pane. A folder that carries a different version number, or a file version that differs from the product version, is normal and is only noted.

Two versions agree when one is the start of the other. `4.13.39` agrees with `4.13.39.59135`, so that pair is not noted at all.

Each reason has a code. See "Reason codes that flag a program" and "Reason codes shown as Info notes". There is no way to clear a flag by hand.

## Reason codes that flag a program
keywords: read-error, no-version, placeholder-version, low-confidence, conflicting-guesses, flagged-by-older-version, attention

Each of these puts a program in the flagged count. The code appears in the AI pack and the CSV, and you can type it in the filter box.

- `read-error`: reading the file failed or stopped part way, so details may be missing. **Notes** shows `Could not read all of the file`. The error text is on the read error line in the detail pane. A file that could not be opened at all is flagged this way too, and so is a file that became online-only between being listed and being read.
- `no-version`: no version was found in the file's details, its name or its folders. **Notes** shows `No version found`.
- `placeholder-version`: the only version found is `1.0.0.0`, `0.0.0.0`, `0.0.0.1` or `1.0.0.1`, which build tools write by default. **Notes** shows `Placeholder version` and the value.
- `low-confidence`: the file has no usable version of its own, and the version shown is a guess. **Notes** shows where the guess came from: `Guessed from folder name`, `Guessed from file name number`, `Guessed from product name` or `Guessed from original file name`. When the file's details hold something that is not a version number, it shows `Metadata is not a version number`.
- `conflicting-guesses`: the file has no usable version of its own, and the names around it state different versions, for example the file name and a folder name, or one file name that holds two versions. One was chosen, but either could be right. **Notes** shows `Names disagree:` and the values.
- `flagged-by-older-version`: the row comes from a scan saved by an older Program Finder that flagged it, and the saved record does not hold enough to work out the reason again. **Notes** shows the older note, or `Flagged by an older version` when there was none.

## Reason codes shown as Info notes
keywords: file-name-differs, original-file-name-differs, product-name-differs, folder-name-differs, file-version-differs, numeric-version-differs, version-differs, placeholder-ignored, info, differences

These never flag a program. They appear after `Info:` in the **Notes** column and under **Differences between sources**. They are kept because now and then one of them is the clue to a problem.

- `file-name-differs`: the file name states a different version from the file's own details. Usually harmless, but it is the one to check if a file may have been renamed or is not the release its name claims. **Notes** shows `File name says` and the value.
- `original-file-name-differs`: the name the EXE says it was built with states a different version. **Notes** shows `Original file name says` and the value.
- `product-name-differs`: the product name mentions a different version. Some installers number their details differently from the product. **Notes** shows `Product name says` and the value.
- `folder-name-differs`: a folder above the file has a different version in its name. Folder names often carry the version of a kit, a framework or a parent product. **Notes** shows `Folder name says` and the value.
- `file-version-differs`: the file version inside an EXE differs from the chosen version. File and product versions are often numbered separately. **Notes** shows `FileVersion says` and the value.
- `numeric-version-differs`: one of the numbered version fields differs from the chosen version. The numbers often carry a later build. **Notes** shows `Numeric version says` and the value.
- `version-differs`: kept for any other source that states a different version. Every source the app reads today has its own code above, so you should not see this one. **Notes** would show the source, `says` and the value.
- `placeholder-ignored`: one of the file's version fields held a placeholder value, so it was not chosen. **Notes** shows `Placeholder`, the value and `ignored`.

## How signer reading works
keywords: signature, signed, unsigned, authenticode, certificate, catalog, publisher, trust

A digital signature is a publisher's stamp on a file. With **Read signers** ticked, the app reads the signing certificate stored inside each EXE, MSI and MSP file.

What you see:

- **Signer**: the name on the certificate.
- **Signed**: Yes when a certificate was found inside the file, No when none was.
- In the AI brief: the full certificate subject, its thumbprint, the date it is valid through, and a line when it had already expired at the time of the scan.

What it cannot see:

- Catalog signatures. Many files that ship with Windows are signed in a separate catalog file instead of inside the file. The app does not look in catalogs, so those files show Signed: No.
- Whether the signature is valid. The app reads the certificate. It does not check that the file is unchanged since it was signed, or that Windows trusts the signer.
- App packages. MSIX and APPX files get no signer and no Signed line.

Signed: No therefore means "no signature stored inside this file", not "untrusted". When the signature could not be read at all, for example because the file was locked, there is no Signed line and the AI brief carries the error.

## What Mark of the Web is
keywords: motw, zone, download url, internet, zone.identifier, blocked

When a browser or mail program saves a file from the internet, Windows attaches a small hidden note to it saying which zone it came from and often the address it was downloaded from. That note is called the Mark of the Web.

The app reads the note if it is there. The detail pane shows it as the download URL and the zone, which is one of Local machine, Intranet, Trusted sites, Internet or Restricted sites.

Anything after a `?` in the address is replaced by `(query removed)` before it is shown or exported, because that part can hold personal tokens.

Not every file has the note. A file with no download URL may still have come from the internet.

## How the saved scan and resume work
keywords: checkpoint, resume, scan-state.json, scan-programs.jsonl, crash, interrupted

While a scan runs in the window, the app keeps a copy of its progress on this PC, so the work is not lost if the scan is cancelled or cut off.

The copy is these files in the `resume` folder of the data folder:

- `scan-programs.jsonl`: one line for every file that has been read. Each line is written to disk as soon as that file is done.
- `scan-listing.jsonl`: listing progress inside the top level folder being listed, written every few seconds. Each line is one folder or file found.
- `scan-state.json`: the folder being scanned, the file types, the **Read signers** choice, the counts, the list of files in each top level folder that has been listed in full, which folders are finished, the folders that could not be read, the files and folders skipped on purpose, the last-write time of each folder that was listed, and the elapsed time.

An older version of Program Finder looks only for `state.json`, `programs.jsonl` and `listing.jsonl`. Those names are still read when the saved scan was written by that older version and has not yet been resumed. The first resume writes the new names and removes the old ones, so the older version cannot load or replace the saved scan.

When you resume:

- A top level folder that was finished is not read again. If the saved scan says a folder was finished but the rows for some of its files are not there, those files are read.
- A top level folder that was listed but not finished is read from the saved list of its files, after that list has been checked against the folder as it is now.
- A top level folder that was being listed is carried on from the last listing save. On a network share, subfolders already listed are not walked again unless their modified time has changed. That check includes a subfolder that held no program file.
- A top level folder that had not been listed yet, or that is new, is listed fresh.
- A file that is already saved is never read twice.
- The counts of subfolders and files start from what was already listed, including a top level folder that was only partly listed, so nothing is counted twice.
- Folders that could not be read and entries skipped on purpose in the earlier part of the scan are kept. A skipped entry that is met again is counted once.
- On a local drive, each directory already listed is listed again by names and attributes, without reading version info. That includes a subfolder that held no program file. On a network share that listing would be slow, so a listed directory is listed again only when its modified time has changed. A file or folder added or renamed since then is picked up. A recorded file that is gone is dropped, and its row is not kept. A folder that cannot be listed is recorded as unreadable, the same way a new scan would record it. A saved scan from an older version has no list of the directories that were listed. On resume, the directories under each listed top level folder are found by their names, and the same local or network check is then applied. A removed empty subfolder is reflected in the subfolder count. While those folders are checked, the status lines show `Checking 12 of 564 top level folders` and the folder being checked. Folder times read during that check are saved, so a later resume can use the network rule. A saved scan that has no folder times still has to find the directories by name on this resume.

A version older than this one does not look at the new file names. It offers nothing to resume, and a new scan in that older version writes `state.json` and `programs.jsonl` beside the newer files without changing them. Use this version, or a later one, to carry the saved scan on.

If the program is ended by force while a row is being written, the last line of `scan-programs.jsonl` can be cut short. The app skips a cut line when it loads the saved scan, reads that one file again on resume, and writes the next row on a line of its own. The cut line is left in the file.

If `scan-state.json` is missing or damaged and a complete `scan-state.json.tmp` is beside it, the app uses that file instead. The same is done for `state.json` and `state.json.tmp` from an older version.

A saved scan written by an older version of Program Finder loads and resumes in a newer one. A saved scan in a newer format than this version knows is not loaded. See "When a scan can and cannot be resumed".

Only one scan is kept. Scans run from the command line are not saved this way.

See "When the saved scan is written and when it is replaced" and "When a scan can and cannot be resumed".

## What the progress display shows
keywords: status, lines, top level folders, step, scanning now, elapsed, unreadable, bar

A top level folder is a folder directly inside the folder you chose to scan.

A scan has two steps. Step 1 lists every matching file in every folder. Step 2 opens each listed file and reads its version details. No top level folder is finished until step 2 has read all of its files, except a folder with nothing to read, which is finished as soon as it has been listed.

From top to bottom, the lines under the tick boxes are:

1. How many top level folders were found, for example `40 top level folders found`. A resumed scan shows that saved total from the start, not `0 top level folders found`.
2. How many are finished and which step the scan is in, for example `12 of 40 top level folders finished` followed by `Step 1 of 2: listing files` or `Step 2 of 2: reading version info` and a count. A resumed scan first checks the folders that were already listed. Line 2 then reads `Checking 12 of 40 top level folders`, and the count moves as the check proceeds.
3. `Scanning now:` and the folder being worked on. A long path has its middle replaced by `…`. In step 2 several files are read at once, all inside one top level folder, and the line shows the folder of the file that finished most recently.
4. Detail for the top level folder being worked on. In step 1: its name, its place in the list, and the subfolders and files found in it so far. In step 2: how many subfolders it has and how many of its files have been read.
5. `Totals so far:` during step 1 and `Totals:` after it: subfolders and files of each type.
6. What has been left out. First the folders that could not be read, for example `3 folders could not be read so far`, or `No folders have been unreadable so far`. Once something has been skipped on purpose its count follows on the same line: `3 folders could not be read so far · 2 files or folders skipped on purpose so far`.
7. `Elapsed` and the working time, the scan date, and the time estimate. While paused, the word **Paused**.

The bar fills its first half as top level folders are listed and its second half as files are read. Before the top level folders have been counted it only moves from side to side.

When the folder you chose holds files but no folders, line 1 says so and line 2 shows only the step and the file count.

A top level folder that could not be opened counts as finished and as unreadable. At the end of the scan the unreadable count equals the number in the yellow banner and in `last-scan.log`, and so does the skipped count.

A junction or symbolic link directly inside the folder you chose is not a top level folder. It is counted as skipped instead.

When the scan has ended, line 6 stays without the words `so far`. It is also shown for a saved scan or a scan file you load, and it is empty when nothing was left out. See "Why some folders cannot be read" and "Why some folders and files are skipped" for the two kinds.

## How the time estimate is worked out
keywords: remaining, eta, estimate, how long, minutes

The estimate is a guess based on how fast the scan has gone so far.

- In step 1 it is based on top level folders listed per second. It covers the rest of step 1 only, and reads `About 6 minutes to finish listing files. Reading time is not known yet`.
- In step 2 it is based on files read per second, and reads `About 25 minutes remaining`.

It shows `Estimating time remaining…` until the current step has run for 15 seconds and has listed at least 3 top level folders in step 1, or read at least 20 files in step 2. A resumed scan starts the estimate again. While a resume is checking folders that were already listed, the line reads `The time estimate starts after this check.`

The speed used is half the average for the whole step and half the average for the last minute and a half, so one slow file does not swing it. The figure is rounded to whole minutes, to 5 minutes above 10 minutes and to 10 minutes above an hour. Under 45 seconds it reads `less than a minute`. Paused time is not counted, and the estimate does not change while the scan is paused.

Where it is weak:

- In step 1, one very large top level folder takes far longer than the others, so the estimate is too low until that folder is done.
- Step 1 says nothing about how long step 2 will take.
- In step 2, MSI files and signer reads are slower than plain EXE reads, so a folder full of them slows the pace.
- A network that speeds up or slows down changes the pace.
- If the scan stalls, the estimate stops falling and slowly rises until files start finishing again.

# Why and when

## Why some folders cannot be read
keywords: access denied, permission, unreadable, banner

The app reads a share with the rights of the Windows account it runs under. When Windows refuses to list a folder, or the folder vanishes or the network drops while it is being listed, the app records the folder with the error, carries on with the rest, and counts it.

The usual causes are a folder your account has no permission to open, a system folder, a path that stopped being reachable part way through, and a drive letter that is hidden because the app runs as administrator.

The count also includes a file or folder whose basic details Windows would not give, even though the line calls them all folders.

Nothing inside an unreadable folder is in the list. The scan is still useful, but it is not complete. See "A banner says folders could not be read".

A folder the app chose not to enter, such as a link to another folder, is not an error and is counted separately. See "Why some folders and files are skipped".

## Why a file shows as unsigned when Windows trusts it
keywords: catalog, signed no, windows files, system32, unsigned

Windows accepts two kinds of signature. One is stored inside the file. The other is stored in a separate catalog file that lists many files at once, which is how most files that ship with Windows are signed.

The app reads only the signature stored inside the file. A catalog-signed file therefore shows Signed: No here while Windows shows it as signed.

Treat Signed: No as "no signature inside the file". To check a Windows file, look at its properties in Explorer or ask your security tools.

## Why the export holds only the rows shown
keywords: filter, export, missing rows, subset, everything

Both exports write what the list is showing. This is on purpose: it lets you filter down to one publisher, one folder or one reason code and send just that, which also keeps the pack small enough for an AI tool.

The cost is that a filter you forgot about shrinks the export without a warning. There is no separate button that exports everything.

Before exporting, look at the filter box and at the line at the bottom of the window. `1,204 shown of 9,800` means the export will hold 1,204 programs. While a scan is running the same line ends with `so far`.

An AI pack records the filter text that was in use in its `filter` field, the number of programs in the list in `totalScanned`, and the number written in `programCount`.

## Why the time estimate changes or is hidden at first
keywords: remaining, estimate, jumps, estimating

It is hidden at first because a few seconds of scanning say very little. The app waits for 15 seconds of work and a minimum amount finished before it shows a figure.

It changes because folders and files are not alike. A folder of small EXE files goes quickly, and a folder of large installers on a slow link does not. The estimate follows the recent pace, so it rises and falls with it.

It changes sharply once, when step 1 ends and step 2 begins, because the two steps are measured differently.

See "How the time estimate is worked out".

## Why a version from a folder name is treated as a guess
keywords: folder name, low confidence, guess, sdk, framework

A folder name is written by whoever organised the share, not by the publisher of the file. A folder called `Revit 2025\SDK 4.8` says something about its contents, but not which number belongs to which file inside it.

So when a file has no version of its own and the only number around is in a folder name, the app shows that number with `low` confidence and flags the program with `low-confidence`. It is the best available guess and should be checked.

When the file does have its own version, a different number in a folder name is only an Info note, `folder-name-differs`, and the program is not flagged.

## Why older saved scans show different counts after an update
keywords: upgrade, old pack, fewer flagged, reassessed, rules

The rules for flagging changed. Older versions flagged a program whenever any two sources differed. The current rules flag only when the version itself is in doubt, and show the rest as Info notes.

When you load a scan file or a saved scan written by an older version, the app works out the flags again from the details stored in the file. The flagged count is therefore usually lower than it was, and every flag now has a reason.

If working a record out again would change its version, the app keeps the saved result as it was. Such a row, if it was flagged, carries the code `flagged-by-older-version`.

The file on disk is not changed by loading it. Export again to get a file with the new reasons in it.

## When the saved scan is written and when it is replaced
keywords: checkpoint, written, cleared, deleted, overwrite

`scan-programs.jsonl` gets one more line each time a file has been read.

`scan-listing.jsonl` gets more lines while a top level folder is being listed, and those lines are written to disk every few seconds.

`scan-state.json` is written again:

- when a scan starts and the folder has been found
- when the top level folders have been counted
- each time a top level folder has been listed in full, and each time one has been finished
- when you click **Pause**
- when the scan finishes, is cancelled or stops with an error
- when the window is closed

Replaced:

- when you start a new scan with **Scan** and the folder is found. The previous saved scan is gone from that moment, finished or not. If the folder is not found, the previous saved scan is kept.

If the saved scan is unfinished, the app asks before the new scan starts. The box begins `An unfinished scan of`, names the folder, and says which step the scan stopped in and how far it had got. It warns `A new scan replaces it, and what it saved cannot be brought back.`

- **Resume saved scan** carries the saved scan on. No new scan starts.
- **Start new scan** starts the new scan, which replaces the saved one.
- **Cancel** does neither. The saved scan stays as it is.

Pressing Enter in the folder box asks the same question. There is no question when the saved scan finished, or when nothing is saved.

Saved scan files that the app cannot read are never written over. A new scan first moves them into a new folder inside the `resume` folder. Its name is `set-aside-` followed by the date and time. When that scan ends, a line under the status lines says `The saved scan files that could not be read were moved to` and that folder. Nothing is deleted. The same is done for a saved scan written in a newer format than this version knows. Before that scan starts, a box says where the files are and asks `Start a new scan now?`

The app never clears it otherwise. A finished scan stays saved so that **File** > **Load previous scan** can show it. Loading a scan file, comparing, exporting and command line scans do not touch it.

To remove it yourself, see "What is safe to delete".

## When a scan can and cannot be resumed
keywords: resume, greyed out, unavailable, cannot resume

A scan can be resumed when all of these are true:

- it was started with **Scan** in the window
- it was cancelled, stopped by an error, or cut off before it finished
- no new scan has been started since
- you are signed in to the same PC as the same Windows user, because the saved scan is kept in that user's data folder
- the folder that was being scanned can still be reached

It does not matter how the scan stopped, which step it was in, or whether it was saved by this version of Program Finder or an older one.

A scan cannot be resumed when:

- it finished. Load it with **File** > **Load previous scan** instead.
- it was run from the command line
- the files in the `resume` folder were deleted
- what you have is an exported scan file. A scan file can be loaded, not resumed.
- the saved files cannot be read. `scan-state.json` is damaged and there is no complete `scan-state.json.tmp` to use in its place, or there are rows with no state file at all.
- the saved scan was written by a newer Program Finder in a format this version does not know. Use the newer version to carry it on.
- another Program Finder window is running a scan, or is paused in one. Only one window at a time can write the saved scan. Wait for that scan to end, or close that window.

In the two cases where the saved files cannot be used, a yellow banner says so when the app starts, and again when you choose **File** > **Load previous scan** or **File** > **Resume unfinished scan**. It gives the folder the files are in. The files are left as they are. See "The app shows an error banner".

**File** > **Resume unfinished scan** is greyed out whenever there is nothing to resume. It stays available when saved files are there that cannot be used, so that choosing it can say where they are.

## Why some folders and files are skipped
keywords: skipped, not listed, left out, junction, symlink, symbolic link, shortcut, recycle bin, node_modules, online-only, cloud, onedrive, offline, placeholder, dfs, deduplicated, mounted drive, alias, reparse

Some things are left out on purpose. Nothing the app finds and leaves out goes unrecorded: it is either one of the two kinds below that are never looked at, or it is counted and listed with a reason.

### Never looked at, and not counted

- Folders with these names are not opened: `$Recycle.Bin`, `System Volume Information`, `node_modules`, `.git`, `.svn`, `@Recycle`, `#recycle`. They hold deleted files, system data or developer working files.
- Files whose ending is not one of the ticked types.

### Skipped, counted and listed with a reason

Each entry has one of these codes.

- `online-only`: a file whose contents are not stored where it is listed. Examples are a OneDrive file that is kept online only, and a file an archiving system has moved off the share. Opening it would download it, so the app does not open it. Windows marks these files as offline or as recalled when read, and that mark is what the app checks.
- `app-alias`: an app execution alias, a small pointer Windows keeps in a user's WindowsApps folder to start a Store app. It holds no program to read.
- `folder-link`: a junction or a symbolic link to another folder. Links are not followed, because one can loop or lead outside the folder you chose. The entry says where the link points when Windows gives that.
- `folder-repeat`: a folder that is the same place as the scan folder, as a folder it sits inside, or as a folder already entered in this scan. Only the folders that are entered once can be reported this way: DFS folders, drives mounted in a folder, and marked folders whose kind Windows would not give. It is also used when more than 8 such folders sit inside one another and Windows cannot say which folder each one is, which looks like a loop.

The window shows how many were skipped, in the yellow banner and on line 6 of the progress display. The names and reasons are in `last-scan.log` and in the `skippedEntries` field of an AI pack. See "A banner says files or folders were skipped on purpose".

### Marked by Windows but read like anything else

Windows marks some files and folders as special without their being links. Windows calls the mark a reparse point. These are read:

- A deduplicated file on a file server that saves space by storing repeated data once.
- A cloud file that is kept on this PC.
- A symbolic link to a file. The file it points to is read and listed under the link's own path, with the size and dates of the file it points to.
- A file with a mark the app does not know. If Windows will not open it, the row is still listed, with the error, and is flagged `read-error`.
- A DFS folder, which is a folder in a namespace such as `\\company\files` that stands for a share on some server, a drive mounted in a folder, and a marked folder whose kind Windows would not give. Each is entered once. If it leads back to a place already in the scan it is reported as `folder-repeat`.
- Any other marked folder, such as a folder inside a cloud-synced library.

The folder you choose to scan is always read, even when it is itself a link.

### What this means for the list

- A program that can only be reached through a junction or a symbolic link to a folder is not in the list. To scan it, choose the link, or the folder it points to, as the folder to scan.
- An online-only program file is not in the list. To scan it, make it available on the PC first, for example with OneDrive's "Always keep on this device", then scan again.
- A file that is listed and then becomes online-only before the app reads it is shown with the read error `Not read: this file is online-only now, and reading it would download it.`
- After a resume, if two DFS folders in different top level folders lead to the same place and only one was listed before the scan was interrupted, the programs there can be listed under both paths.

Earlier builds of Program Finder left out every file and folder that carried a reparse point, and did not count them. A scan saved or exported by one of those builds has no list of skipped entries, so an empty list in an older file does not mean nothing was skipped.

## Why a mapped drive looks empty when run as administrator
keywords: elevated, administrator, drive letter, z:, folder not found, unc

A mapped drive letter such as `Z:` belongs to the signed-in user. A program started with "Run as administrator" runs under a different sign-in, and Windows often does not show it the same drive letters.

When the app runs as administrator it shows a yellow banner that says so. A scan of a drive letter may then fail with `Folder not found`, or find nothing.

Either start the app normally, without "Run as administrator", or type the full network path, for example `\\server\share\Software`.

# What to do if...

## A banner says folders could not be read
keywords: yellow banner, access denied, unreadable, could not be read, permission

What it means: Windows refused to list some folders, or they stopped being reachable. Everything else was scanned. Programs inside those folders are missing from the list.

The banner reads, for example, `2 folders could not be read.` followed by `They are listed with the reason in the export and in last-scan.log.` The export it means is the AI pack. When the scan also skipped something on purpose, the same banner says so between the two. See "A banner says files or folders were skipped on purpose".

What to do:

1. Find out which folders. Open `last-scan.log` in the logs folder. It lists the first 50 with the reason Windows gave. An AI pack lists all of them in its `discoveryErrors` field. The window itself shows only the count.
2. If the reason is about access or permission, sign in with an account that can open those folders, or ask for access, then scan again.
3. If the reason is about the network or a path that was not found, check the share is reachable and scan again.
4. If the app is running as administrator and you scanned a drive letter, see "Why a mapped drive looks empty when run as administrator".
5. If those folders do not matter to you, nothing needs doing.

See "You need to find the log" for where the log is.

## A banner says files or folders were skipped on purpose
keywords: yellow banner, skipped on purpose, online-only, link, junction, symbolic link, alias, repeated folder, left out

What it means: the scan found files or folders and chose not to read them. Everything else was scanned. The banner reads, for example, `5 files or folders were skipped on purpose (1 online-only file, 1 app execution alias, 2 links to other folders, 1 repeated folder).` followed by `They are listed with the reason in the export and in last-scan.log.` Programs behind a skipped entry are missing from the list.

What to do:

1. Find out which ones. Open `last-scan.log` in the logs folder. It lists the first 200, each with its code and reason, and where a link points. An AI pack lists all of them in its `skippedEntries` field. The window itself shows only the counts.
2. For `online-only` files: if you need them in the list, make them available on the PC first, then scan again. This downloads them, which is why the app does not do it for you.
3. For `folder-link` entries: if the folder the link points to matters, scan that folder, or choose the link itself as the folder to scan.
4. For `folder-repeat` entries: nothing needs doing. The same folder was already read under another path.
5. For `app-alias` entries: nothing needs doing. There is no program file behind them.

See "Why some folders and files are skipped" for what each code means, and "You need to find the log" for where the log is.

## The scan is slow on a network share
keywords: slow, takes long, hours, speed up, faster

What it means: every file has to be opened over the network, and signer reading opens each one a second time. Step 1 can also be slow when folders hold very many files.

What to do:

1. Untick **Read signers** if you only need versions. This is the biggest saving.
2. Untick file types you do not need.
3. Scan one subfolder at a time instead of the whole share.
4. Leave it running. You can filter and export the rows that have arrived, and **Pause** it when the network is needed for something else.
5. If you must stop, click **Cancel**. The scan is kept and can be carried on later from **File** > **Resume unfinished scan**.

The time estimate is hidden for the first 15 seconds of each step and is only a guess. See "How the time estimate is worked out".

## The app or the PC closed during a scan
keywords: crash, closed, power cut, restart, lost, interrupted

What it means: the scan stopped, but the files it had already read are saved on this PC.

What to do:

1. Start Program Finder again.
2. When the box says a scan was interrupted, click **Resume**.
3. If no box appears, open **File** > **Resume unfinished scan**.

The scan carries on with the folders that were not finished. Files that were already saved are not read again, and their rows are in the list straight away.

A little work is done again. If the scan was in step 1, listing carries on from the last save, so at most a few seconds of listing are done again. If it was in step 2, the files that were being read at that instant, seven at most, are read again. See "Update Program Finder during a scan".

Closing the window during a scan saves the position and exits. There is no question to answer. The same happens when a person clicks the close button, and when an update asks the window to close.

If **Resume unfinished scan** is greyed out, there is no unfinished scan saved. See "When a scan can and cannot be resumed".

Do not use **Scan** to carry on. A new scan replaces the saved one. The app asks first while an unfinished scan is saved. Click **Resume saved scan** in that box to carry the saved scan on.

## The export says nothing matches the filter
keywords: nothing to export, empty, filter

What it means: the filter box holds text that no row contains, so the list is empty, and the export writes only what the list shows. The red banner reads `Nothing matches the filter, so there is nothing to export.`

What to do:

1. Clear the filter box, or change the text until rows appear.
2. Export again.

## The pack is too large for an AI tool
keywords: too big, size limit, upload, tokens, split

What it means: an AI pack holds a full evidence card for every program, so a large share makes a large file.

What to do, smallest change first:

1. Export in parts. Type a publisher, a folder name or a reason code in the filter box, export, then change the filter and export again. Each pack holds only the rows shown.
2. Send only what needs checking. Filter by a reason code such as `low-confidence` or `no-version` and export that.
3. Use **Export CSV** instead. It has one line per program and leaves out the evidence card and the evidence list.
4. For a handful of programs, select each row and use **Copy AI brief**.

## A version looks wrong or cut short
keywords: truncated, cut off, missing digits, wrong version, leading zero, beta

What it means: the **Version** column shows the chosen version tidied into plain numbers, and tidying can lose something. This is a known limitation.

- Only the first four parts are kept. `1.2.3.4.5` shows as `1.2.3.4`.
- A part longer than five digits is cut short. `1.2.123456` shows as `1.2.12345`, and a date-style first part such as `20240115` loses its leading digits.
- Zeros at the front of a part are dropped. `1.02` shows as `1.2`.
- Letters and anything after the numbers are dropped. `1.2.3-beta` shows as `1.2.3`.

What to do:

1. Select the row and read the product version and file version lines in the detail pane. They show the text exactly as stored in the file.
2. Look at **Version evidence** for the other candidates and where each came from.
3. If the chosen source is simply the wrong one for this product, go by the evidence list. The AI pack carries every candidate in its `evidence` field.

If the version is a guess from a name, the row is flagged and **Notes** says where it came from.

## A program is flagged and you think it is fine
keywords: false alarm, flagged, amber, dismiss, clear flag

What it means: the flag says the app could not stand behind the version. It says nothing about whether the program is safe or wanted.

What to do:

1. Read the reason. Hover over the **Notes** cell, or select the row and read the **Needs a closer look** box.
2. If the reason is a guess from a folder or file name and you know the version is right, nothing needs doing. The flag stays, because the app has no way to know what you know.
3. If the reason is `read-error`, the file may have been locked or unreachable at that moment. Scan that folder again.
4. If the row carries `flagged-by-older-version`, scan the folder again to get a current reason.

There is no way to clear a flag by hand. To leave flagged rows out of an export, filter for the rows you want before exporting.

## A program is not flagged and you think it should be
keywords: missed, not flagged, should be flagged, wrong but not flagged

What it means: the flag only asks "is this version in doubt". A file whose own details state a version clearly is not flagged, even if that version is old, the file is unsigned, or the file name says something else.

What to do:

1. Look after `Info:` in the **Notes** column. Differences between sources are listed there without flagging the row.
2. To find renamed or mislabelled files, type `file-name-differs` in the filter box.
3. To find unsigned files, export a CSV and sort by the `isSigned` column.
4. To find out whether a version is the newest, hand the pack to an AI. The app does not check that.

The app does not look for malware and does not check licences.

## The export is missing programs you saw in the list
keywords: missing rows, fewer, incomplete export, not all

What it means, most likely first:

- The filter box was not empty. The export holds only the rows shown.
- You were in the compare view. The export holds only the group on screen: **Added**, **Missing** or **Changed**.
- The scan was still running. The export holds the files read up to that moment, and an AI pack written then is marked as in progress.

What to do:

1. Clear the filter box and check the line at the bottom of the window shows the full count.
2. Leave the compare view by loading the scan again.
3. Wait for `Scan finished.` and export again.

In an AI pack, compare `programCount` with `totalScanned`, and look at `filter`, to see what a pack holds.

## The app shows an error banner
keywords: red banner, yellow banner, error, message, stopped

A red banner means something did not happen. A yellow one is a warning and the work carried on.

Red:

- `Choose at least one file type.` Tick a file type, then scan.
- `Folder not found:` and a path. The folder does not exist or cannot be reached from this account. Check the spelling and the network. For a drive letter, see "Why a mapped drive looks empty when run as administrator".
- `Cannot read` and a path. The account has no right to open the folder you chose.
- `Could not open that scan file.` or `Could not compare those scan files.` The file is not a Program Finder scan file, or it is damaged.
- `Could not write the pack.` or `Could not write the CSV.` The folder cannot be written to, the file is open in another program, or the check after writing failed. Save somewhere else.
- `Could not resume the saved scan.` The saved files could not be opened. Try again, or start a new scan.
- `The saved scan files are in use by another Program Finder window.` That window is running a scan, or is paused in one. Wait for its scan to end, or close that window, then try again. Nothing was changed.
- `Nothing matches the filter, so there is nothing to export.` Clear the filter box.
- `This result has no file path to open.` or `Could not open the file location.` Explorer could not be opened for that row.
- `Could not copy to the clipboard.` Another program is holding the clipboard. Try again.

When a scan stops on an error the status lines read `Scan stopped.` An error the app did not expect ends with `Log:` and the path of `app.log`. If files had already been read, they are kept, and the scan can be carried on from **File** > **Resume unfinished scan**.

Yellow:

- A count of folders that could not be read. See "A banner says folders could not be read".
- A count of files or folders that were skipped on purpose, with how many of each kind. It shares one banner with the count above when a scan has both. See "A banner says files or folders were skipped on purpose".
- `Program Finder is running as administrator.` See "Why a mapped drive looks empty when run as administrator".
- `There is no saved scan to load.` or `There is no unfinished scan to resume.` Nothing is saved on this PC for this user.
- `The saved scan on this PC could not be read` and the folder its files are in. It cannot be loaded or resumed. The files are left as they are, and a new scan moves them aside instead of writing over them. See "When the saved scan is written and when it is replaced".
- `The saved scan on this PC was written by a newer Program Finder` and the folder its files are in. This version does not know that format. Use the newer version to load it or carry it on. The files are left as they are.
- `This pack was written by a newer Program Finder.` Some details in the file may not show in this version.
- A message that settings could not be saved. The scan still runs, but the folder and tick boxes will not be remembered.

A separate message box titled Program Finder means an unexpected error. It gives the path of `app.log`.

## The scan finds nothing
keywords: empty, no results, nothing found, zero programs

What it means: the scan ended with `No executables or installer packages were found.`

What to do:

1. Check the tick boxes. Only the ticked file types are looked for.
2. Check the folder in the box is the one you meant, and that it opens in Explorer from this account.
3. If the app runs as administrator and the folder is on a drive letter, type the `\\server\share` path instead.
4. Look for a yellow banner. It says whether folders could not be read and whether files or folders were skipped on purpose, for example links to other folders or online-only files.
5. Check whether the programs sit in a folder that is never opened. See "Why some folders and files are skipped".

## You need to find the log
keywords: log, logs, last-scan.log, app.log, where, support

1. Hover over **Log folder** at the bottom right of the window. The tip shows the full path. It cannot be clicked.
2. Open that folder in Explorer. You can paste `%LOCALAPPDATA%\ProgramFinder\logs` into Explorer's address bar.

- `last-scan.log` is a summary of the most recent scan that ended: when it ran, the folder, the counts, whether it was cancelled, the first 50 folders that could not be read, and the first 200 files and folders that were skipped on purpose, each with its reason.
- `app.log` collects unexpected errors with their technical detail. This is the one to send when reporting a fault.

# Where things are stored

## The Program Finder data folder
keywords: localappdata, location, files, folder, data

Everything the app keeps for itself is in one folder for each Windows user: `%LOCALAPPDATA%\ProgramFinder`. On this PC that is `{dataFolder}`.

Inside it:

- `settings.json`: your choices. See "Settings".
- `logs`: two log files. See "Logs".
- `resume`: the saved scan. See "Saved scan".

The only other files the app writes are the exports you save yourself and the pack a command line scan writes. It never writes to the folder it scans.

## Settings
keywords: settings.json, remember, defaults, don't ask again, reset

`settings.json` holds the folder you last scanned, which file type boxes are ticked, the **Read signers** choice, and whether to ask about the last scan at start-up.

It is written when a scan starts, and when you tick **Don't ask again** in the start-up box.

To get the start-up question back after ticking **Don't ask again**, close the app and delete `settings.json`. The app starts with everything ticked and an empty folder box, and asks again. Or open the file in Notepad and change `"askToLoadLastScan": false` to `true`.

## Logs
keywords: last-scan.log, app.log, log files

The `logs` folder holds two files.

- `last-scan.log`: a short summary of the most recent scan that finished or was cancelled, from the window or the command line. It is replaced every time. It lists at most 50 of the folders that could not be read and at most 200 of the files and folders skipped on purpose. An AI pack holds all of them.
- `app.log`: unexpected errors, added to each time one happens. It is never trimmed by the app.

Neither file holds the list of programs.

## Saved scan
keywords: resume, scan-state.json, scan-programs.jsonl, checkpoint, resume folder

The `resume` folder holds the one scan the app has saved.

- `scan-programs.jsonl`: every file read so far, one per line, with all its details.
- `scan-listing.jsonl`: listing progress inside the top level folder being listed. A line cut short by a crash is skipped, and that one entry is found again on resume.
- `scan-state.json`: the folder, the options and how far the scan got. A file called `scan-state.json.tmp` can appear for a moment while this is being written. If the program is ended at that moment the file can stay behind. It does no harm, and the next time the saved scan is written it is cleared.
- `state.json`, `state.json.tmp`, `programs.jsonl` and `listing.jsonl`: left only while a saved scan written by an older version has not yet been resumed.

These files are what **File** > **Load previous scan** and **File** > **Resume unfinished scan** use. They can be large after a big scan.

A folder here whose name starts with `set-aside-` holds saved scan files the app could not read and moved out of the way of a new scan. The app does not use them again. See "When the saved scan is written and when it is replaced".

See "How the saved scan and resume work".

## Exports
keywords: ai pack, csv, json, where saved

The app does not keep copies of your exports. An AI pack or a CSV is written once, to the place you pick in the save box, and the app does not track it afterwards.

The suggested name is `program-finder-` followed by the date and time, ending in `.json` or `.csv`.

A scan file you load is read and left as it is.

## What is safe to delete
keywords: delete, clean up, remove, reset, disk space

Close Program Finder first.

- `logs\last-scan.log` and `logs\app.log`: safe to delete at any time. They are created again when needed.
- `settings.json`: safe to delete. The app forgets the last folder and goes back to everything ticked.
- The `resume` folder: safe to delete if you do not need the saved scan. After that there is no previous scan to load and nothing to resume. Delete the whole folder, not one file from it. That includes `scan-state.json`, `scan-state.json.tmp`, `scan-programs.jsonl` and `scan-listing.jsonl`, and the older names `state.json`, `state.json.tmp`, `programs.jsonl` and `listing.jsonl` when they are still there.
- A folder inside `resume` whose name starts with `set-aside-`: safe to delete on its own. It holds saved scan files the app could not read, and the app does not use them again.
- The whole `ProgramFinder` data folder: safe to delete. The app starts as if for the first time.

Do not delete the `resume` folder while a scan is running or paused.

Export files are yours. The app never deletes them.

# About

## About Program Finder
keywords: version, about, build

Program Finder {version}

Program Finder lists the program and installer files on a drive or share, reads the version details each file carries, and exports them as a pack an AI assistant can check against the publishers' sites.

Files are only read. Nothing is installed, launched or changed.

Settings, logs and the saved scan are kept in `{dataFolder}`.

This help is built into the app and works without an internet connection.

## Using this help
keywords: f1, find, search, topics, links, close

1. In the main window, press F1 or open **Help** > **Program Finder Help**.
2. Click a topic in the list on the left. Its text shows on the right.
3. To find a topic, type in the box above the list. It reads `Find a topic` when empty. Press Ctrl+F to jump to it.
4. The list shows only the topics that match every word you typed. Topics with the words in their title come first. Clear the box to see them all again.
5. A topic title shown as a link opens that topic.
6. Press Esc to close the help. The main window keeps working while the help is open.

Text in the topic can be selected and copied.

**Help** > **About Program Finder** shows the version.
