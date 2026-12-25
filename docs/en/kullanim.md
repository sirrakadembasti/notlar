# User guide

[← Home](../../README.en.md) · [Türkçe](../tr/kullanim.md)

## Language

Notum starts in Turkish if Windows is in Turkish, otherwise in English. To change it, go to Settings > General & Editor > **Dil / Language** and press **Restart now**; your open note is saved. If you used Notum before version 1.8.0, it stays in Turkish until you change it (Ayarlar > Genel & Editör).

Your notes, folders, tags and own templates are not translated. Spell checking follows the selected language; you can turn it off on the editor toolbar.

## Keyboard shortcuts

You can change shortcuts under Settings > **Shortcuts**. `Ctrl + V` and `Esc` are fixed.

| Shortcut | Action |
| --- | --- |
| `Ctrl + N` | New note |
| `Ctrl + K` | Quick search |
| `Ctrl + S` | Save now |
| `Ctrl + P` | Print |
| `Ctrl + F` / `Ctrl + H` | Find / replace in the note |
| `Ctrl + B` / `I` / `U` | Bold / italic / underline |
| `Ctrl + Shift + X` | Strikethrough |
| `Ctrl + L` / `E` / `R` / `J` | Align left / center / right / justify |
| `Ctrl + Shift + K` / `Ctrl + Shift + L` | Code / task list |
| `Tab` / `Shift + Tab` | Increase / decrease list indent |
| `Ctrl + V` / `Ctrl + Shift + V` | Paste / paste as plain text |
| `Ctrl + click` | Open a link |
| `Ctrl + 1..6` | Switch between the views in the left menu |
| `Esc` | Close the open window or bar |

## Searching and linking notes

- In quick search, narrow the results with `folder:"Work"`, `tag:project`, `is:pinned`, `is:favorite` and `is:locked`. Type `>` to list commands.
- Type `[[` in a note and choose another note's title to link the two.

## Locked notes

- The note's text and attachments are encrypted with your password. The note's title and the attachments' file names are not.
- An attachment of a locked note opens in other programs as a read-only copy. If you change it, save it under another name and attach it again.
- Open notes you locked before version 1.7.0 once with their password; their attachments are encrypted at that moment.
- The **Dashboard Lock** hides the app's screen but does not encrypt notes. Lock sensitive notes separately.

## Limits

| What | Limit |
| --- | --- |
| Folders / tags | 10 / 10 |
| Custom templates / custom themes | 20 / 20 |
| Note text / note title | 20,000 / 200 characters |
| Tag name / other names | 32 / 60 characters |
| Active reminders per note | 2 |
| Attachments per note | 10 files, 50 MB in total |
| Automatic backups | 10 files, 1 GB in total (the newest 3 are always kept) |
| Trash | Permanently deleted after 30 days (can be turned off in Settings) |

Limits only stop new additions; existing or restored items are not deleted.

## Where are my notes?

Notes are in `%LocalAppData%\Notum\notum.db`, and attachments are in the `attachments` folder next to it. Uninstalling Notum does not delete them.

## Troubleshooting

- **The update check fails:** Security software on work computers may block Notum. Install the new version manually from the [download page](https://github.com/sirrakadembasti/notlar/releases/latest) or ask your IT department for permission.
- **Notum does not start with Windows:** Turn it on under Settings > **General & Editor**. If security software blocks it, Notum helps you add the shortcut by hand.
- **Changing the installation type:** Uninstall Notum and install it again; your notes are not deleted.
