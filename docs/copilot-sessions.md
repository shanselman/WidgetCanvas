# Copilot Sessions

See which sessions in the GitHub Copilot app and GitHub Copilot CLI need you, on Windows and WSL.

Add **Copilot Sessions** from the Widget Canvas gallery. There is nothing to set up. CLI sessions are listed while they are open, app sessions until you archive them or close the app. Sessions in the cloud, in Codespaces or over SSH are not listed.

Select a session to open it in the app or bring its terminal forward. You answer and approve there. The widget changes no Copilot settings and uses no AI credits.

| Full view | Session card | Compact view |
| :---: | :---: | :---: |
| ![Copilot Sessions with a project and the three sessions it started in two repositories, then a chat and folders. Two sessions need input, three are working and one is unread](images/copilot-sessions.png) | ![Card for a session waiting for plan approval, with its model, mode, branch, context use and a button to answer it](images/copilot-sessions-card.png) | ![Compact view with only the two sessions that need input and the unread one](images/copilot-sessions-compact.png) |

## Read the list

| Icon | Meaning |
| --- | --- |
| Question mark | Needs input: a question, a plan or an approval |
| Exclamation mark | Failed |
| Moving dots | Working |
| Blue dot | Unread, or finished in a terminal while you weren't looking |
| Gray dot | Idle |
| Hollow dot | Unknown. Update Widget Canvas to read this version of Copilot. |
| Stopwatch | Has a scheduled prompt (`/every` or `/after`) |
| Pull request | Purple is merged, green is open, red is closed and dashed gray is a draft |

Other themes can change these colors. Indented sessions were started by the one above them. The app's Projects come first, each with its icon from the app and every session it coordinates. Point at a session to open its card, with details such as its model and context use.

## Change the view

- **Filter** by project, by where sessions run or by how long they have been idle. It still tells you when a session outside the filter needs you.
- **Hide** a folder or session with the crossed-out eye, or right-click it. Sessions started there later are hidden too. The button beside the filter brings them back.
- **Compact view** shows a summary and the first few sessions that need input, failed or are unread.
- **Folder color** follows the app. Right-click a folder to change it for this widget only.
- **Theme** follows the app. **… > Theme** changes it for this widget only.
- **Size:** drag an edge. **… > Fit height to list** makes the height follow the list again.

In a group, the widget follows the Windows theme and has no **Theme** or **Fit height to list**.

## What it reads

Everything is read on this PC, and nothing is sent. Widget Canvas saves only your view choices, including the project names and session IDs they apply to.

- **Copilot's session files**, in `.copilot/session-state` in your Windows and WSL home folders, or wherever `COPILOT_HOME` puts them. The widget reads that setting from each running Copilot. The files include your conversations, but the widget keeps only names, states, times, counts and model settings.
- **The app's local database**, for its theme, folder colors, project icons and session details such as names, unread marks and pull requests.
- **The app's log**, to notice questions from MCP servers. The widget keeps only which sessions are waiting and since when.
- **Terminal titles and visible text**, to find a session's tab and to notice questions from MCP servers or on startup. To tell tabs with the same name apart, it briefly writes a blank character to the terminal.

It looks into WSL only while a WSL terminal is open.
