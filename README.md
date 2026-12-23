<p align="center">
  <img src="Assets/brand/logo.png" alt="Tempo logo" width="128" height="128">
</p>

<h1 align="center">Tempo</h1>

<p align="center">
  A free, open-source time tracker and invoicing app for Windows.<br>
  Track hours per client and project, watch your budgets, then turn your time into polished PDF invoices and quotes.<br>
  <strong>No account. No server. No telemetry. MIT licensed.</strong>
</p>

<p align="center">
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-1E6BF0"></a>
  <img alt="Platform: Windows 11" src="https://img.shields.io/badge/platform-Windows%2011-0752F1">
  <a href="../../releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/ColeDonMedia/tempo-time-tracker?color=19C59A&label=release"></a>
  <img alt="Languages: 13" src="https://img.shields.io/badge/languages-13-4ED2FB">
</p>

<p align="center">
  <a href="#features">Features</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#install">Install</a> ·
  <a href="#integrations-bring-your-own-key">Integrations</a> ·
  <a href="#privacy">Privacy</a> ·
  <a href="#build-from-source">Build from source</a>
</p>

![Tempo overview, dark theme](docs/screenshots/dark-overview.png)

> **Status: stable.** Download the installer or portable exe from [Releases](../../releases/latest).
> Every build runs hundreds of logic and UI checks in all 13 languages before it ships.

## Features

### Track your time
- **Timer** with pause/resume, a progress ring and a tray icon. Forgot to start? Tell Tempo *"I began 20 minutes ago"*.
- **Global shortcut** (default `Ctrl+Alt+Space`) starts or pauses from any app. Inside Tempo, `Ctrl+Space` does the same.
- **Mini timer** (`Ctrl+M`): a tiny always-on-top window with the clock, start/pause/stop and a project picker.
- **Command palette** (`Ctrl+K`): jump anywhere, switch the timer or create things from the keyboard.
- **Focus rounds** (Pomodoro): 25 minutes on, 5 off, or your own lengths. Set a **daily goal** as well as a weekly one.
- **Reminders** when you're at the computer but not tracking, and an end-of-day warning if a timer is still running.
- **Idle detection**: when you come back, keep the time, remove it, or remove it and stop.
- **Day timeline**: see your day as blocks, spot **overlapping entries** and fill **untracked gaps** in one click.
- **Activity suggestions** (opt-in, off by default): Tempo notes which app is in front every 30 seconds and suggests entries for time you forgot. Nothing leaves your PC, and notes are deleted after 14 days.
- **Live calendars**: subscribe to the secret iCal address of your Google, Outlook or iCloud calendar, and meetings appear on the Day tab, ready to become entries.
- **Start with Windows**: Tempo can open quietly in the tray when you sign in.

### Manage entries
- Add, edit, **split**, **merge** and **duplicate** entries. Tick several to **bulk-edit** (project, billable, tags) or delete them.
- **Billable / non-billable** flag and **tags** on every entry.
- **Weekly timesheet**: type hours straight into a project × day grid.
- **Import** calendar files (`.ics` from Outlook, Google or Apple, repeating events included) or your history from **Toggl, Harvest or Clockify** CSV exports. Re-importing never creates duplicates.
- **Deposits:** ask for a deposit (an amount like `500` or a percent like `25%`) when you create an invoice. The PDF shows "Deposit due now" and "Balance after deposit"; payments and status work as before.
- **Automatic late fees** (off by default; Settings, Billing defaults): once an unpaid invoice is past its grace period, Tempo adds your late fee once, tells you, and offers Undo. Never to quotes, paid or void invoices.
- **E-invoice export (UBL 2.1 XML)** from the invoice list. This is a best-effort, Peppol BIS 3.0 style file: it is **not validated** against the official Peppol / EN16931 schematron, and Tempo has no country codes or bank accounts to fill every mandatory field. **Factur-X / ZUGFeRD** (XML embedded in a PDF/A-3) is **not implemented**. Check the file with your own validator before sending it through a Peppol access point.
- **App rules** (Settings, Focus & activity): "when Figma has been in front for 10 minutes and no timer is running, offer to start the timer on project P". Tempo only offers; it never starts a timer itself. Works only while the opt-in *Track which app I'm using* setting is on.
- **Undo** for every delete, plus a *Recently deleted* list in Settings.

### Clients, projects and money
- **Clients** as real records: email, phone, billing contact, tax ID, default rate, currency and payment terms. Each **project** has its own hourly rate, or a **flat rate** (fixed fee) billed in parts as the work goes, plus an optional **job-site address** and **job status** (Lead, Scheduled, In progress, Done).
- **Budgets**: hours, amount, fixed fee or monthly retainer, with alerts at 80% and 100%.
- **Expenses** with receipt files, billable onto invoices, and a CSV export of the list you are looking at.
- **Client statements (PDF)**: invoices and payments between two dates with a running balance, what is still owed and how overdue it is (0 to 90+ days). Currencies are listed separately, never added together.
- **Reports**: filter by date, client, project or tag, group by any of them (or by team member), and export to CSV or PDF.
- **Profit**: set what an hour costs you and reports show cost, profit and margin.
- **Several currencies**: bill clients in their own currency; an exchange-rate table converts everything into yours for reports.

### Invoices and quotes
- Live preview and PDF export with tax, discounts, PO number, due date, 14 currencies, your logo and payment instructions.
- **Three templates** (Classic, Minimal, Bold) and an optional **timesheet page**.
- **Quotes** that turn into invoices in one click, and **recurring invoices** for retainers.
- **Invoices without a project** for one-off jobs, and **quantity and unit** on each line (for example 3 × visit).
- **Mark as paid** for money that arrived outside Tempo, with the date and method.
- **Partial payments** with a **payment method** (Venmo, Stripe, Square, cash, check, bank transfer), **late fees**, and *Mark as unpaid* to undo a payment recorded by mistake.
- **Get paid by Venmo or Stripe**: add your Venmo username or a Stripe payment link and each invoice carries a **pay-now link and QR code** for the amount still owing. Payments are optional, and Tempo never stores card or bank details.
- **Reminders due**: the Invoices page lists overdue invoices until you send a reminder or snooze it, with Windows notifications. *Mark as sent* records invoices you sent outside Tempo.
- Paid, Partial, Overdue and Void at a glance, and **receivables** on the Overview (outstanding and overdue, per currency). Billed entries are marked, so nothing is invoiced twice.
- **CSV export for your accountant**: *Export CSV* on the invoice list writes one row per invoice (dates, status, subtotal, discount, one column per tax, late fee, total, paid, balance); *Export line items* writes every line. Plain numbers with a dot, spreadsheet formulas in text are defused.
- **Payment receipts (PDF)** for any payment, showing the balance left after it, and an *Export payments* CSV of the money received.
- **Duplicate** an invoice or quote: a fresh number and date, with no payments, sending history or billed time carried over.
- **Taxes**: a second tax line (for example GST + PST), **EU reverse charge** with the required wording, and a **tax report** per tax and currency.
- **Email from Tempo**: opens a ready-to-send email in your mail app with the PDF attached, in the invoice's language. You press Send yourself, unless you switch on automatic reminders below. Overdue invoices get a **payment reminder** button.
- **Automatic payment reminders by email (optional, off by default)**: in *Settings → Billing defaults* you can let Tempo send the reminder and a fresh invoice PDF itself, over your own SMTP account (STARTTLS only; Tempo never sends a password without TLS, and port 465 / implicit TLS is not supported, use 587).
  - **One sender.** The sender role is a synced claim: switching it on here claims it (after a confirmation if another computer holds it), and only the computer that holds the newest claim sends. With no claim, or another computer's, nothing is sent. The on/off switch, mail server and device id stay on each computer and are kept when you restore a backup. Nothing is sent while Tempo is closed.
  - **Gated.** Each send re-checks the invoice (not paid, void or unsent; balance and due date; not handled by Square; the client is not marked *Never send automatic reminder emails*; the address is a real one, not an AI assistant's guess). It sends only inside your window (default 8:00 to 18:00, weekdays only) and at most 10 a day. The first automatic send needs your one-time approval, shown with a preview of that email.
  - **Safe.** A reminder is recorded only after the server accepts the message. If the outcome is unknown (Tempo closed mid-send, a timeout) Tempo does not resend: the invoice shows on the *Reminders due* card with *Count as sent* or *Send again*. A refused address also shows there. A wrong login switches automatic sending off with a notice; temporary errors retry after 15 minutes, 1 hour, then 4 hours.
  - **Private.** The password is DPAPI-encrypted on this computer only (never in the data file, backups or sync folder). Gmail and Microsoft 365 need an *app password*, not your normal one. The send log (`autosend.log`, no passwords or message bodies) stays in the data folder and is not synced. *Send test email* goes only to your own from-address. AI assistants cannot turn this on or change the mail settings.

### Integrations (bring your own key)
Connect your own accounts in *Settings → Integrations*. Keys are encrypted with Windows' per-user protection (DPAPI) and kept in their own file, so they never appear in backups, sync files or problem reports.

| Service | What it does | Key you need |
|---|---|---|
| **Square** | *Send with Square* creates the invoice in your Square account (customer, lines, discount, taxes, due date). Tempo shows the recipient and exact amount; Square emails it only after you confirm. Payments sync back every 15 minutes and mark the invoice *Paid*. A *Sandbox* switch lets you test first. | Access token from your free app in the Square Developer Console |
| **Stripe** | Use a Stripe payment link as the invoice's pay link. Tempo adds the invoice number, checks completed payments every 15 minutes and records them. | Restricted key with *Checkout Sessions: Read* |
| **GitHub** | *Pick a task* fills the description with an issue assigned to you. | Read-only personal access token |
| **Jira** | Same, with your Jira issues. | API token |
| **Asana** | Same, with your Asana tasks. | Personal access token |

### Sync and teams (no server, no account)
- Pick a folder you already sync (OneDrive, Dropbox, Google Drive, a network share). Each PC or teammate writes its own file there every 2 minutes and reads the others'.
- The newest edit wins and deletions travel. Anything removed by sync lands in *Recently deleted*, and a large batch of deletions waits for you to confirm.
- Each entry carries the name of whoever tracked it, and reports can group by member.

### Safe data
- **Time zones**: everything is stored in UTC and shown in the zone you choose.
- **Atomic saves** with a `.bak` copy, and recovery from a damaged file.
- **Automatic daily backups** to any folder you choose.

### Built for everyone
- **13 languages**: English, Español, Français, Deutsch, Português (Brasil), Italiano, 日本語, 简体中文, 한국어, Nederlands, Polski, Русский and Türkçe. The last four are machine-generated and have not been reviewed by native speakers. Tempo picks your Windows language on first run, and invoices are issued in the language you choose.
- **Accessibility**: works with screen readers, visible keyboard focus everywhere, and respects high contrast, "transparency effects off" and "animation effects off".
- **Glass interface**: Mica backdrop, translucent cards, light and dark themes.

## Screenshots

**Projects and clients:** rates, budgets and contact details at a glance.

| | |
|---|---|
| ![Projects](docs/screenshots/dark-projects.png) | ![Clients](docs/screenshots/dark-clients.png) |

**Time entries and the weekly timesheet:** edit one entry or type a whole week.

| | |
|---|---|
| ![Time entries](docs/screenshots/dark-entries.png) | ![Weekly timesheet](docs/screenshots/dark-timesheet.png) |

**Bulk edit and the day timeline:** fix many entries at once, spot overlaps and fill gaps.

| | |
|---|---|
| ![Bulk edit](docs/screenshots/dark-entries-bulk.png) | ![Day timeline with overlaps and gaps](docs/screenshots/dark-day.png) |

**Reports and invoices:** filter, group, export, and bill.

| | |
|---|---|
| ![Reports](docs/screenshots/dark-reports.png) | ![Invoices, light theme](docs/screenshots/light-invoices.png) |

**Light theme and the command palette** (`Ctrl+K`).

| | |
|---|---|
| ![Overview, light theme](docs/screenshots/light-overview.png) | ![Command palette](docs/screenshots/light-palette.png) |

**Mini timer** (`Ctrl+M`): a 200 × 100 always-on-top timer. Picking another project saves the running session and starts the new one.

<p align="center">
  <img src="docs/screenshots/dark-mini.png" alt="Mini timer, dark" width="200">&nbsp;&nbsp;
  <img src="docs/screenshots/light-mini.png" alt="Mini timer, light" width="200">
</p>

**Your language:** the whole app, here in German.

![Overview in German](docs/screenshots/de-dark-overview.png)

**Invoice PDF:** written by Tempo's own PDF engine with embedded fonts, so accents and non-Latin text come out right. Each invoice can carry a pay-now link and QR code.

<p align="center"><img src="docs/screenshots/invoice-pdf.png" alt="Sample invoice PDF" width="520"></p>

<sub>Screenshots use Tempo's built-in demo data (fictional clients and projects).</sub>

## Install

Download from the [latest release](../../releases/latest):

- `Tempo-Setup-<version>.exe`: installer (per-user, no admin rights needed)
- `Tempo.exe`: portable, single file, no installation
- `SHA256SUMS.txt`: checksums for both

**Requirements**

- Windows 11. The Mica and Acrylic backdrops need version 22H2 or newer; older versions use the solid style.
- The free [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0). The installer tells you if it's missing.

Release builds are only code-signed when a certificate is configured, so Windows SmartScreen may show "Windows protected your PC". Check the download against `SHA256SUMS.txt`, then choose **More info → Run anyway** if you trust it.

Installing over an older version keeps your data.

### Updates

Every push to `main` that passes the tests publishes a new GitHub release, and Tempo copies update themselves from it.

- **Check for updates and install** (Settings → About) checks right now, then downloads, verifies and installs a newer release and restarts. It works with automatic checking off.
- With *Check GitHub for new versions* on (Settings → About), Tempo looks for a newer release every 4 hours.
- With *Install updates automatically* on (the default once checking is on), it downloads the update, checks it against the release's SHA-256 checksum (and that it is signed by the same certificate, if your copy is signed), and installs it when it won't get in your way: no timer is running, no dialog is open, and you have been away from the keyboard for 5 minutes. A verified update that is still waiting is also applied when you quit Tempo. A paused timer does not block an update; its time is saved and is still there after the restart.
- **Installed version:** runs the installer silently and restarts Tempo.
- **Portable exe:** downloads `Tempo.exe` next to the running one as `Tempo.exe.new`, swaps it in (the old one is kept briefly as `Tempo.exe.old` and removed on the next start) and restarts. If that folder isn't writable, Tempo offers the release page instead.
- To turn it off: untick *Install updates automatically* (you then get an **Install update** button in the notification), or untick the check itself (Tempo then only looks when you click the button).

**For maintainers:** releases are versioned `<Major>.<Minor>.<CI run number>` using the Major.Minor in `Tempo.csproj`, so every merge to `main` is newer than the last. Pushing a `v*` tag by hand still releases that tag's csproj version. Because `2.9.<run number>` sorts above any `2.9.x` tag, bump **Minor** in `Tempo.csproj` for a manually tagged release.

**winget:** manifests are in [`packaging/winget/`](packaging/winget/) (validated with `winget validate`).

### Something wrong?

Use *Settings → About → Report a problem*. It opens a pre-filled GitHub issue with the error log. Your user folder, user name, PC name and sync folder are hidden, and nothing is posted until you submit it.

## AI assistants

Let Claude (or any app that supports MCP) read your projects and invoices, and, only if you switch it on in *Settings → AI assistants*, add projects, clients and milestones, create invoices, record payments and list overdue invoices. It can never delete anything, invoices are only ever opened as email drafts for you to send, and reminders it writes are text only. Tempo caps what it can do (20 invoices an hour, no duplicate payments) and tells you each time it changes something. Tempo does not read your email; the assistant uses its own email connection. Step-by-step setup for Claude Desktop, Claude Code and other apps: [docs/ai-assistants.md](docs/ai-assistants.md).

## Privacy

Tempo works entirely on your computer. Your data lives in `%LOCALAPPDATA%\TempoStudio\tempo-data.json`.

It makes **no network requests** unless you turn one of these on or click the button that starts it:

| Feature | What it contacts | When |
|---|---|---|
| Update check | GitHub, for the latest version number | When enabled, or when you click *Check for updates and install* |
| Calendar subscriptions | The calendars you add | Every 30 minutes |
| Install update | GitHub, to download the installer or exe | Automatically when *Install updates automatically* is on, otherwise when you click Install or *Check for updates and install* |
| Integrations | Square, Stripe, GitHub, Jira or Asana, with your own key | Only the ones you connect |

- **Activity suggestions** and **sync** never use the internet. Sync only reads and writes files in the folder you choose.
- No analytics, no crash reporting, no accounts.

## Build from source

Prerequisites (both free):

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
git clone https://github.com/ColeDonMedia/tempo-time-tracker.git
cd tempo-time-tracker
dotnet run
```

**Checks** (the same ones CI runs):

```powershell
powershell -File scripts/test.ps1          # build + self-test (SelfTest.cs) + UI test (every page and tab in all 13 languages)
powershell -File scripts/test.ps1 -Full    # + Release build with warnings as errors + single-file publish
```

**Releases:** pushing a tag such as `v2.9.0` makes GitHub Actions run the tests, build the exe and the Inno Setup installer, sign both (when the `SIGNING_CERT_BASE64` and `SIGNING_CERT_PASSWORD` secrets are set) and attach them to a release with SHA-256 checksums. See [`.github/workflows/build.yml`](.github/workflows/build.yml).

### Developer options

These only work when the `TEMPO_DATA_DIR` environment variable points at a scratch folder, so they can never touch real data:

```powershell
$env:TEMPO_DATA_DIR = "$env:TEMP\tempo-demo"
.\Tempo.exe --demo                                       # placeholder test data (Debug builds)
.\Tempo.exe --demo --shot out --theme Dark --lang de     # render each page, tab, dialog and the mini view to PNG
.\Tempo.exe --demo --sample-pdf out.pdf --template Bold  # write a test invoice PDF and exit (Debug builds)
.\Tempo.exe --selftest out.txt                           # run the self-test suite (PASS/FAIL lines)
.\Tempo.exe --demo --uitest out.txt                      # drive every page, tab and dialog in every language
```

## Project layout

```
Assets/                  app icon (tempo.ico) and brand/logo.png
Pages/                   one file per page (Overview, Entries, Invoices, Settings...)
Themes/                  dark and light colour dictionaries, shared styles
Strings.*.cs             translation tables (9 languages per row; Strings.Nl/Pl/Ru/Tr.cs are one-language side tables)
Pdf.cs, Qr.cs            in-house PDF writer (with font subsetting) and QR encoder
Square.cs, Integrations.cs, IntegrationClient.cs   bring-your-own-key integrations
Sync.cs                  folder sync between PCs and teammates
SelfTest.cs, UiTest.cs   the test suites
docs/screenshots/        README screenshots (demo data)
installer/               Inno Setup script
packaging/winget/        winget manifests
scripts/                 test and signing scripts
.github/workflows/       CI and release build
.claude/, CLAUDE.md      Claude Code setup (test-first workflow, review agents)
```

## Credits and license

Tempo has **no third-party dependencies**. The glass UI, the data layer, the PDF writer and the QR encoder are all written in-house on top of .NET and WPF.

Tempo is released under the [MIT License](LICENSE).

---

<p align="center"><sub>Built by Cole at <a href="https://coledonmedia.com">Cole Don Media</a> with Claude Code</sub></p>
