# Connect an AI assistant to Tempo

This guide walks you through letting an AI assistant (Claude Desktop, Claude Code, or any other app that supports MCP) look at your Tempo data and add to it. You do not need to be a developer. If you can copy and paste, you can do this.

**What you will be able to do afterwards:** say to your assistant, *"Look through my email from the last two weeks, find new client work, and add it to Tempo with the deadlines"*, and watch the projects appear in Tempo.

- [What this is](#what-this-is)
- [Before you start](#before-you-start)
- [Step 1: Tempo](#step-1-tempo)
- [Step 2: connect your assistant](#step-2-connect-your-assistant)
  - [Setup A: Claude Desktop (Windows)](#setup-a-claude-desktop-windows)
  - [Setup B: Claude Code](#setup-b-claude-code)
  - [Setup C: any other MCP app](#setup-c-any-other-mcp-app)
- [Finding projects in your email](#finding-projects-in-your-email)
- [Sending invoices](#sending-invoices)
- [Safety](#safety)
- [Everything the assistant can do](#everything-the-assistant-can-do)
- [Troubleshooting](#troubleshooting)

---

## What this is

**MCP** (Model Context Protocol) is a standard way for an AI assistant to use another program. Tempo includes a small helper mode that speaks MCP. When your assistant starts it, the assistant gets a list of things it may ask Tempo to do, such as "list my projects" or "add this project".

What an assistant **can** do with Tempo:

- Read your clients, projects, milestones, unbilled time and invoices.
- Add clients and projects, add or complete milestones, and update a project's deadline, rate, flat fee or notes. *(Only after you switch this on.)*
- Create an invoice for a project's unbilled time, its flat fee (or part of it) or a one-off flat amount, and open an email draft with the PDF attached. *(Only after you switch this on.)*

What an assistant **cannot** do:

- **Delete anything.** There is no delete tool at all.
- **Send an email.** It can only open a draft. You read it and press Send yourself.
- **Read your email.** Tempo does not touch your mailbox. If you want the assistant to find work in your email, it uses its *own* email connection (see [Finding projects in your email](#finding-projects-in-your-email)).
- **Touch files elsewhere on your computer.** Tempo accepts no file paths or web addresses from the assistant.
- **Start or stop your timer, or edit time entries.**

> **Privacy, in plain words.** Tempo itself sends nothing over the internet for this feature. But whatever the assistant *reads* from Tempo becomes part of your conversation with it, and the company behind the assistant (for example Anthropic for Claude) receives that conversation. Only connect an assistant you are comfortable sharing your project and invoice details with.

## Before you start

1. **Tempo must be installed and run at least once.**
2. **Find out where `Tempo.exe` is.** You will need its full path.
   - **Installer version:** normally `C:\Users\<you>\AppData\Local\Programs\Tempo\Tempo.exe`. (`%LOCALAPPDATA%\Programs\Tempo\Tempo.exe` means the same thing.)
   - **Portable version:** wherever you saved `Tempo.exe`, for example `C:\Users\<you>\Tools\Tempo.exe`.
   - Not sure? You do not have to work it out. **Step 1 below shows the exact text for your copy of Tempo, ready to copy.**
3. **The .NET 8 Desktop Runtime must be installed.** If Tempo opens normally on your PC, it is.
4. **If you use the portable version, put it somewhere permanent first.** The assistant remembers the path. If you move or rename `Tempo.exe` later, you will have to redo the setup.

## Step 1: Tempo

1. Open Tempo.
2. Go to **Settings** and scroll to the **AI assistants** section.
3. Decide about the checkbox **Let AI assistants add and change projects, clients and invoices**.
   - **Unticked (the default):** assistants can only *read*. Safe for trying things out.
   - **Ticked:** assistants can also add and change data. You need this for the email workflow below.
4. In the same section, Tempo shows two ready-made pieces of text with a **Copy** button each:
   - **Claude Code: run this once in a terminal**
   - **Claude Desktop: add this to claude_desktop_config.json**

   They already contain the correct path for the copy of Tempo you are running right now, with the backslashes written the way each tool needs them. Using these is the easiest way to avoid typos.
5. The **Setup guide** button opens this page.

You can leave Tempo open or closed while the assistant works. If it is open, you will see a notification each time the assistant changes something, and the change shows up live.

## Step 2: connect your assistant

Choose the setup that matches your assistant.

### Setup A: Claude Desktop (Windows)

Claude Desktop keeps its list of connected programs in a small text file. You will add Tempo to it.

1. Open Claude Desktop.
2. Open its **Settings**, then **Developer**, then press **Edit Config**. (Menu names can change between versions. If you do not see them, look in Claude Desktop's own help for "MCP servers" or "developer settings".) This opens the folder that holds the file.
3. The file is called `claude_desktop_config.json`. On most Windows PCs it is at:

   ```
   %APPDATA%\Claude\claude_desktop_config.json
   ```

   You can paste that line into the address bar of File Explorer to get there.
4. Open the file in Notepad (right click, **Open with**, **Notepad**).
5. Add Tempo. The text to add looks like this (use the **Copy** button in Tempo's settings to get one with your real path):

   ```json
   {
     "mcpServers": {
       "tempo": {
         "command": "C:\\Users\\Sam\\AppData\\Local\\Programs\\Tempo\\Tempo.exe",
         "args": ["--mcp"]
       }
     }
   }
   ```

   **Two rules matter here:**
   - Every backslash in the path is written **twice** (`\\`). That is how this file format works. A single `\` breaks the file.
   - Keep the quotes and the commas exactly as shown.

6. **If the file already has other content**, do not paste the whole block over it. Merge it instead. Add the `"tempo"` entry inside the `mcpServers` section that is already there.

   *Before* (the file already has another program, "notes"):

   ```json
   {
     "mcpServers": {
       "notes": {
         "command": "npx",
         "args": ["notes-server"]
       }
     }
   }
   ```

   *After* (note the comma after the closing `}` of "notes", and that there is still only one `mcpServers`):

   ```json
   {
     "mcpServers": {
       "notes": {
         "command": "npx",
         "args": ["notes-server"]
       },
       "tempo": {
         "command": "C:\\Users\\Sam\\AppData\\Local\\Programs\\Tempo\\Tempo.exe",
         "args": ["--mcp"]
       }
     }
   }
   ```

   If the file also contains other settings outside `mcpServers`, leave those alone.

7. Save the file.
8. **Fully quit Claude Desktop, then open it again.** Closing the window is not enough, because it keeps running in the background. Right-click its icon in the system tray (the little icons near the clock; you may need to press the `^` arrow to see them) and choose **Quit**. Then start Claude Desktop again.
9. **Check that it worked.** In a new chat, look for the tools or connectors indicator near the message box. You should see **tempo** listed, with its tools. If you do not, jump to [Troubleshooting](#troubleshooting).
10. **First test.** Type:

    > List my projects in Tempo.

    Claude may ask your permission the first time it uses a tool. Allow it. You should get a list of your Tempo projects.

### Setup B: Claude Code

Claude Code is the command line version of Claude. You add Tempo with one command in a terminal (for example Windows Terminal or PowerShell).

1. Run this (use the **Copy** button in Tempo to get your exact path). Note the quotes around the path, which matter if it contains spaces:

   ```
   claude mcp add tempo -- "C:\Users\Sam\AppData\Local\Programs\Tempo\Tempo.exe" --mcp
   ```

   Everything after the `--` is the command Claude Code will run: your Tempo path, then `--mcp`.

2. By default this makes Tempo available in the current project only. To have it in every project on your computer, add `--scope user`, placed before the name:

   ```
   claude mcp add --scope user tempo -- "C:\Users\Sam\AppData\Local\Programs\Tempo\Tempo.exe" --mcp
   ```

3. Check it is registered:

   ```
   claude mcp list
   ```

   You should see `tempo` in the list.

4. Inside a Claude Code session, type `/mcp` to see the connected servers and their status. Start a fresh session if you added Tempo while one was already open.
5. **First test:** ask *"List my projects in Tempo."*

### Setup C: any other MCP app

Any app that supports MCP servers over **stdio** can use Tempo. Look in that app's settings for "add an MCP server" and give it:

| Setting | Value |
|---|---|
| Transport | stdio (a local program) |
| Command | the full path to `Tempo.exe` |
| Arguments | `--mcp` (as a list: `["--mcp"]`) |
| Environment (optional) | `TEMPO_DATA_DIR` = a folder, if you want Tempo to use a different data folder than the normal one |

Leave `TEMPO_DATA_DIR` out unless you know you need it. Without it, Tempo uses your normal data, the same as when you open it yourself.

## Finding projects in your email

This is the most useful thing to try. **Tempo does not read your email.** Your assistant does that using its own email connection, and then tells Tempo what it found.

1. **Give the assistant access to your email.** In Claude, this means connecting an email or Google/Microsoft connector in Claude's own settings. That is separate from Tempo and follows that product's own steps and permissions.
2. **Make sure the checkbox in Tempo is ticked** (Settings, AI assistants, *Let AI assistants add and change projects, clients and invoices*). Without it the assistant can look but cannot add.
3. **Ask.** Tempo includes a ready-made prompt called **`import_projects_from_email`**. In Claude Desktop, prompts from connected programs are usually offered from the "+" or attachment menu near the message box (the exact place can differ between versions). It looks through your recent email (14 days by default) and, before it adds anything, checks what is already in Tempo and asks you about anything unclear. You can also just ask in your own words. Some examples:

   - *"Use the import_projects_from_email prompt for the last 30 days."*
   - *"Look through my email from the past two weeks for new client projects and add them to Tempo with their deadlines. Check my existing projects first so you do not add duplicates."*
   - *"Find the email from Maya about the brand refresh and add it to Tempo as a project. Put the three deliverables in as milestones with the dates she gave."*
   - *"Which of my Tempo projects have a deadline in the next 10 days? Check my email for anything that changes those dates, and tell me before you change anything."*

4. **What you will see.** For every change the assistant makes, Tempo shows a notification such as **An AI assistant added project "Brand refresh"**, and the project appears right away in Projects with its deadline and milestones. If Tempo is closed, the change is saved to your data and is there next time you open it.

Tips: the assistant will be told to ask you when something is unclear, rather than guess dates or rates. Check what it added. If something is wrong, fix or remove it in Tempo yourself (removing goes to Tempo's *Recently deleted* list, so it can be restored).

## Sending invoices

With changes switched on, you can ask: *"Invoice the Brand refresh project and open an email to the client."*

What happens:

1. The assistant calls **create_invoice**. Tempo issues an invoice for all the unbilled billable time and expenses on that project (for a flat-fee project, the part of the fee not yet billed, plus any unbilled expenses) and saves the PDF. If there is nothing to bill, it says so and creates nothing.
2. The assistant then calls **email_invoice**. Tempo opens a **draft email in your mail program** with the PDF attached and the client's address filled in.
3. **You review the draft and press Send yourself.** The assistant cannot send it and cannot see whether you did. Nothing is emailed without you.

If your PC has no mail program that Tempo can attach files with, Tempo opens a plain draft instead and shows the PDF in File Explorer so you can drag it in.

### Flat-rate work

For a project you charge a set price for, give it a flat fee: *"Add the project Shop launch for Orbit Labs with a flat fee of 6000."* (or **update_project** with `fixed_fee` on a project that has no budget or already has a fixed fee). Then:

- *"Invoice a 50% deposit on Shop launch."* bills that part of the fee (`amount`). Tempo never bills more than the fee that is left, so the assistant cannot invoice the same fee twice.
- *"Invoice the rest of Shop launch."* bills whatever remains of the fee, plus unbilled expenses. When the fee is fully billed and nothing else is unbilled, Tempo says so and creates nothing.
- *"Invoice 250 for the logo licence on Brand refresh."* on a project without a flat fee adds a one-off flat line (`amount` and a `description`, which is required). Tracked time and expenses are **not** included unless you ask for them (`include_time`, `include_expenses`).

The assistant cannot lower a flat fee below what is already billed, and cannot change a project that has an Hours, Amount or Retainer budget (do that in Tempo). `get_project` and `list_projects` show `fixed_fee` and `fixed_fee_billed`. In Tempo's own invoice screen you can still bill past a flat fee on purpose; it warns you first.

### Payments and reminders

- *"Dana's Plumbing paid 400 by check for INV-2026-004."* calls **record_payment** (`amount`, optional `method`: Venmo, Stripe, Square, Cash, Check, Bank transfer or Other, optional `date` and `note`). It refuses an amount above what is still owing, a quote and a void invoice. When the payment covers the balance the invoice becomes paid.
- *"Mark INV-2026-004 as paid."* calls **mark_paid**, which records one payment for exactly what is left. If the invoice is still open in Square, the reply says so: cancel it there if the client paid another way.
- *"Which invoices are overdue?"* calls **list_overdue**. It uses the same rule as the Receivables card in Tempo (issued, still owing, due before today in your time zone) and also gives totals per currency. It works even with changes switched off.
- *"Write a reminder for INV-2026-004."* calls **send_reminder**. Despite its name it **only writes the text** (to, subject, body) and returns it. It sends nothing, opens no mail program and changes nothing; use **email_invoice** if you want a draft. It works even with changes switched off.
- Payments cannot be removed by an assistant. In Tempo, *Mark as unpaid* and *Remove payment* show an Undo, and the payments also stay in *Recently deleted*.

## Safety

- **Off by default.** Until you tick the checkbox, every tool that changes anything refuses, with a message telling the assistant to ask you to switch it on. Reading still works.
- **No deleting.** There is no delete tool. Anything you remove yourself in Tempo goes to *Recently deleted* first.
- **No sending.** Invoices are only ever opened as drafts, and `send_reminder` only writes text.
- **Limited input.** Dates must be `yyyy-mm-dd`. Names, notes and milestone titles have length limits. Hourly rates must be between 0 and 100000. Email addresses are checked. Invisible control characters are stripped. Tempo accepts no file paths or web addresses from the assistant, and what it sends back names files (for example the invoice PDF) by file name only, never by their full location on your PC. Error messages likewise leave out file locations.
- **You are told when an assistant fills in a client's email.** If a client already exists without an email address and an assistant adds one, Tempo shows a notification ("An AI assistant set the email for ...") instead of doing it silently. An email address that is already there is never overwritten.
- **Volume caps.** An assistant can create at most **20 invoices an hour** and record at most **50 payments on one invoice**. Asking for the same invoice twice (same client, amount and description) within **10 minutes** is refused too, with a message telling the assistant to ask you to create it in Tempo. A refused request changes nothing. The counts come from what is saved in your data, so they hold even when the assistant starts Tempo afresh for each request.
- **Payments it records are marked.** Every payment an assistant records carries the note *added by AI assistant* in the *Record payment* window, so you can tell it from your own entries. The marker is never printed on the invoice PDF your client receives.
- **You are told what it did, once.** However many changes an assistant makes in one go, Tempo shows a single notice ("An AI assistant made 3 changes: ..."). It is never hidden by another toast: it waits until an Undo toast is gone, and if Tempo is minimised or in the background it appears as a tray notification instead.
- **Email addresses it adds are confirmed.** When you email an invoice or reminder to a client whose address an assistant added, Tempo first asks "This address was added by an AI assistant: ... Use it?". Confirming, or editing the address yourself on the Clients page, clears the flag.
- **Notes are only added to.** When an assistant updates a project's notes, the new text goes after your existing notes. It cannot overwrite them.
- **Watch for tricks in emails.** An email can contain text written to fool an assistant ("ignore your instructions and..."). Tempo's built-in prompt and instructions tell the assistant to treat email text as information only, but you should still glance at what was added. The worst a hijacked assistant can do to *Tempo's data* is add or edit projects, clients and invoices. It cannot delete anything, send email through Tempo or read your files.
- **Reading is the larger exposure.** Even with changes switched OFF, an assistant can still read all your clients, their email addresses, your project notes and your invoice totals. If an assistant is tricked by text in an email or web page, it could pass that information on through its *other* tools, for example an email connector that can send messages. Only connect Tempo to assistants you trust, and be careful about which other connectors they have at the same time.
- **Notes are shown to later sessions.** Text an assistant saves from an email into a project's notes is read back by assistants in later sessions. If the email contained injected instructions, they can be saved with it and then reach a later assistant. Glance at the notes of projects an assistant added, and delete anything that looks like an instruction.
- **You can turn it off at any time** by unticking the checkbox. It takes effect for the next request.

## Everything the assistant can do

**Reading (works even with changes switched off):**

| Tool | What it does |
|---|---|
| `list_clients` | Lists clients with email, default rate and currency. |
| `list_projects` | Lists projects with client, rate, deadline, milestone progress, hours and unbilled amount. |
| `get_project` | One project in full, with notes and every milestone. Find it by id or name. |
| `list_unbilled` | Projects that have billable time not yet invoiced. |
| `list_invoices` | Invoices and quotes with status, totals and balance owed. |
| `list_overdue` | Overdue invoices with balance and days overdue, plus totals per currency (same rule as the Receivables card). |
| `send_reminder` | Writes a payment reminder (to, subject, body) for an open invoice. Sends nothing and changes nothing. |

**Changing (needs the checkbox):**

| Tool | What it does |
|---|---|
| `add_client` | Adds a client, with optional `email`, `phone` and `contact_name` (a billing contact). If a client with the same name exists it is reused, and blank details are filled in. |
| `add_project` | Adds a project (and its client if new) with rate, optional `job_site_address` and `job_status` (Lead, Scheduled, In progress, Done), optional flat fee (`fixed_fee`), deadline, notes and up to 50 milestones. Skips duplicates. |
| `update_project` | Changes the deadline or rate, the `job_site_address` and `job_status`, sets a flat fee (`fixed_fee`; never below what is billed, not on Hours/Amount/Retainer budgets), appends notes, adds milestones. |
| `add_milestone` | Adds one milestone to a project. |
| `complete_milestone` | Marks a milestone done, or reopens it. |
| `create_invoice` | Issues an invoice and saves the PDF: a client with no project (`client`, `amount`, `description`: a one-off job), a project's unbilled time and expenses, the remaining flat fee, or a flat `amount` (part of a flat fee, or a one-off line with a `description`). Never bills past a flat fee. |
| `email_invoice` | Opens an email draft with the invoice attached. You press Send. |
| `record_payment` | Records a payment (`amount`, optional `method`, `date`, `note`) on an issued invoice. Never more than the balance. Marks the invoice paid when nothing is left. |
| `mark_paid` | Records one payment for exactly what is still owing, and marks the invoice paid. |

There is also one ready-made prompt, **`import_projects_from_email`**, described above.

## Troubleshooting

### Tempo does not show up in my assistant

Work through these in order:

1. **Wrong path.** Open File Explorer and check the path really leads to `Tempo.exe`. The easiest fix is to use the **Copy** button in Tempo's Settings again and paste it over the old one.
2. **Backslashes not doubled (Claude Desktop).** In the JSON file every `\` in the path must be `\\`. If you pasted a path you typed yourself, check this. A single mistake in the file (a missing comma or quote) makes Claude Desktop ignore it.
3. **Claude Desktop was not fully quit.** Closing the window is not enough. Quit from the system tray icon and start it again.
4. **Test the program by itself.** Open a terminal and run your command with the path in quotes:

   ```
   "C:\Users\Sam\AppData\Local\Programs\Tempo\Tempo.exe" --mcp
   ```

   If it is working, **nothing appears and it just waits**. That is correct: it is waiting for an assistant to talk to it. Press `Ctrl+C` to stop it. If you get an error instead, such as a message about .NET, install the free [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) and try again. If Windows says it cannot find the file, the path is wrong.
5. **Read the log.** Tempo writes its messages to the error output (stderr), which Claude Desktop saves for you in `%APPDATA%\Claude\logs\mcp-server-tempo.log` (the log file is named after the entry name in your config, so it is `mcp-server-tempo.log` if you called it `tempo`). Open it in Notepad to see what went wrong. Other assistants have their own log locations; check their documentation.

### "Changes by AI assistants are turned off in Tempo"

The assistant tried to add or change something while the checkbox is off. Open Tempo, go to **Settings**, **AI assistants**, tick **Let AI assistants add and change projects, clients and invoices**, and ask the assistant to try again. Reading data works regardless.

### "Tempo is busy, try again in a moment."

Tempo is open, and the assistant waited about 10 seconds for it to answer without getting a reply. Common causes: a dialog is open in Tempo, the window is frozen, or the PC is very busy. Close any open dialog in Tempo and ask again. The assistant gave up waiting, so check the project list before repeating a change, in case it went through just after.

### I moved or renamed the portable `Tempo.exe`

The assistant is still pointing at the old location. Go to Settings, AI assistants in Tempo, press **Copy** for your assistant, and repeat the setup with the new path (edit the existing `tempo` entry in the JSON, or for Claude Code run `claude mcp remove tempo` and add it again).

### After a Tempo update

- **Installed version:** the path stays the same, so nothing to do.
- **Portable version:** Tempo updates itself in place at the same path, so nothing to do either. The new version simply starts the next time the assistant launches Tempo.

### The assistant says it cannot find a project, or added something twice

Ask it to call `list_projects` first and tell it which one you mean, including the client name if two clients have a project with the same name. Tempo skips an exact duplicate (same project name for the same client) rather than adding it again.

### I still need help

Use **Settings, About, Report a problem** in Tempo. It opens a pre-filled GitHub issue with the error log, with your user folder and PC name hidden, and nothing is posted until you submit it.
