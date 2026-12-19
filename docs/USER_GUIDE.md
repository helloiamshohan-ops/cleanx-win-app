# CLEANX WIN — User guide

A short, honest walk-through. The theme: you always see why something is listed, and you always get
an undo.

## 1. First start

The window has a sidebar with sixteen pages and a status bar showing the current page. Nothing runs
automatically — no auto-scan, no auto-clean, no background service.

The **Dashboard** shows your health score, disk and memory figures and history. A brand-new install
has a lower score because no scan exists yet; that is not a warning, it is a missing measurement.

## 2. Smart Scan

Press **Start scan**. The page shows the current category, path and progress. You can cancel at any
time; a cancelled scan is recorded as cancelled.

Results appear per category: bytes, file count, skipped count and status. A category with a status
detail such as "12 items skipped (too recent)" is telling you the age rule did its job.

A scan measures. It does not clean.

## 3. Smart Cleaner

Categories are listed on the left with a checkbox, safety level and measured size. Select the ones
you want, click a category to see the individual files on the right, then press **Clean selected**.

A confirmation dialog shows how many categories, how many bytes and where the files go. After you
confirm, files are **moved into quarantine**, not erased:

```text
%LocalAppData%\CleanXWIN\quarantine\<date>\<session>\<id>\<filename>
```

Anything that fails — locked file, vanished file, failed safety re-check — is reported as failed and
counted as zero bytes recovered.

Tips:

* Start with `user-temp`, browser caches and thumbnails. They are the safest and usually the
  largest.
* `windows-update` and `installer-cache` are lower priority: Windows needs some of those files to
  patch itself quickly.
* The recycle bin category empties the bin itself and cannot be undone from the app. The dialog says
  so.

## 4. Deep Cleaner

Choose an analysis, pick a folder and run it:

* **Large files** — everything above your size threshold.
* **Duplicate files** — groups confirmed with SHA-256. The page shows the hash and the members.
* **Empty folders** — directories containing no files.
* **Stale items** — files untouched for N days.

There is no delete button here, on purpose. If you want something gone, note the path, then decide
whether you really want it gone. Duplicate removal always needs a human decision about *which* copy
to keep.

## 5. Privacy Cleaner

Recent-item lists, jump lists, Run dialog history, clipboard and DNS cache. Each row shows what it
affects and how big it is. Categories that CLEANX WIN refuses to touch — cookies, saved passwords,
tokens, autofill, payment data — are listed as unavailable with the reason, so you know it is a
decision rather than an oversight.

## 6. Uninstaller

Search for an application, select it and press **Uninstall**. MSI products run through
`msiexec /x {GUID}`; others run their own uninstaller. Scripts and remote uninstallers are refused.

Afterwards, **Analyse leftovers** lists folders and registry keys that probably belonged to the
application. Nothing is preselected. Review each path before removing anything.

## 7. Startup Manager

Shows what starts with Windows: Run keys, startup folders and scheduled tasks. Missing targets and
duplicate commands are flagged. Security products are marked as non-toggleable.

**Disable** does not delete the entry; it is moved into a backup store and can be **Enabled** again.
If a program really must not start, disabling is reversible and safer than deleting.

## 8. Disk Analyzer

Pick a drive or folder, set a depth and analyse. You get a treemap of the biggest folders, the
largest files and a per-extension breakdown. This page is read-only: it exists so you can find the
40 GB folder you forgot about, not to delete it.

## 9. System Optimizer

A diagnostics table and a recommendation list. Each recommendation explains why, what could go
wrong, and how to reverse it. The only switch that changes anything is **Storage Sense** — Windows'
own automatic cleanup setting.

You will not find "free RAM" buttons here. Freeing standby memory makes Windows slower, not faster,
and the page says so.

## 10. System Tools

A fixed list of diagnostics: DNS flush, `ipconfig`, `sfc /verifyonly`, `DISM /CheckHealth`,
`chkdsk /scan` (read-only), `systeminfo`, `powercfg /energy`. Tools that need administrator rights
ask for confirmation, then show the UAC prompt. If you cancel the prompt, the app says so instead of
pretending it worked.

The tabs below show services, scheduled tasks, drivers, network adapters and recent error events.
**Save diagnostic bundle** writes a report to a folder you choose — useful before asking for help.

## 11. Automation

Create a job: name, time, schedule (daily, weekly, monthly, custom interval), and the categories you
approve for automated cleanup.

Saving creates a real Windows scheduled task in the `CleanXWIN` folder. When it fires, it runs
`CleanXWIN.exe --automation-run <jobId>` with no window. Automated cleanups are **quarantine-only**
and limited to your approved categories; anything else is skipped.

Pause and resume are available on the page. Deleting a job removes both the database record and the
scheduled task.

## 12. Backup & Recovery

Your undo button. Sessions list what was quarantined, when and how much. Select an item and press
**Restore selected** — the file is hashed first, and if it does not match the recorded SHA-256 the
restore is refused rather than writing damaged data.

**Delete expired** removes quarantine items past the retention period. It shows the count and size
before doing anything. Files that are still inside their retention window are never touched.

## 13. Reports

Choose cleanup or scan, press **Build**, then export to CSV or HTML into a folder. The report
includes measured bytes, per-category breakdown and outcomes. Failed and skipped bytes appear
separately — a report is not a marketing page.

## 14. Settings

* **Notifications** — in-app toasts.
* **Confirm before every cleanup** — leave this on.
* **Quarantine instead of deleting** — leave this on. Turning it off only affects categories that
  use the recycle bin rather than the quarantine store; the safety engine still runs.
* **Include caution categories by default** — whether caution-level items start selected.
* **Quarantine days** — how long the undo window lasts.
* **Whitelist** — folders that are never touched. Examples: your projects folder, a portable app
  directory, a second drive you manage yourself.
* **Database health** — integrity check and snapshot.

## 15. About

Version, build, runtime, data location, licence and the signing disclosure. The binaries are
unsigned; SmartScreen may warn you. Verify the SHA-256 checksum from the release page.

## Uninstalling and data

Uninstalling removes the program. Your history and quarantine live in `%LocalAppData%\CleanXWIN`.
Restore anything you need first, then delete that folder to leave no trace.

## Keyboard and accessibility notes

* Tab order follows the visual order; every action has a text label, not only an icon.
* The dark theme uses a high-contrast text colour on dark surfaces; the accent colour is reserved
  for state and emphasis, not for body text.
* Window sizing is resizable; the layout uses star sizing rather than fixed pixel widths so text
  scaling does not clip.
* The light theme is not implemented; the settings page states this rather than offering a broken
  switch.
