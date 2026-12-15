---
name: arrange-windows-widgets
description: Show, move, resize, group, detach, lock, hide or pin Widget Canvas cards on the Windows desktop, another monitor, or the Windows 11 Win+W board.
---

With the installed app, choose **Float** in Widget Canvas. Drag the top header or resize the edges. The **…** menu offers **Group with**, **Ungroup this widget** (formerly **Detach**), **Move up**, **Move down** and **Hide widget**. The selected window mode (**Normal window**, **Always on top** or **Behind apps**) and **Lock position and size** apply to the entire group.

Importing doesn't pin a widget. For the board alone, choose **Library only**. Press **Win+W → + (Add widgets)** and look for **Canvas Widgets** under C (formerly **Widget Canvas** under W), not your saved widget's name. Select **My Widget → Add widget**, then choose the saved widget on the board and select **Save**. If you cannot operate the Windows UI, give these steps rather than claiming placement. For a new widget see https://widgetcanvas.net/SKILL.md.

Only if the user is in a Widget Canvas source checkout containing `scripts\Widget.ps1`, you can also use PowerShell 7. Run `.\scripts\Widget.ps1 List` to resolve names to IDs. If two titles match, ask which ID; never guess. Use `Open` if the desktop host is closed.

```powershell
$widget = '.\scripts\Widget.ps1'
& $widget Show -Id blood-sugar
& $widget Group -Id tea -Target blood-sugar
& $widget Place -Id blood-sugar -Monitor 2 -Right -Y 20 -Width 360 -Height 560
& $widget Behind -Id tea
& $widget Lock -Id tea
& $widget List
```

- `Group` moves **Id** into **Target**'s window. `Up`/`Down` reorder one member. `Detach` makes a separate window. `Hide` removes one desktop placement without deleting the saved recipe or unpinning it.
- `Place`, `Behind`, `Normal`, `Top`, `Lock`, `Unlock` affect the whole group. Unlock before moving a locked group and restore lock afterward. `-X` and `-Y` are offsets in device-independent pixels from the work area's top left. `-Right` uses the right edge instead of X. Display 1 is primary; others sort left to right, then top to bottom. An absent display falls back to primary.
- `Behind` lowers a regular window when it loses focus. It is not part of the wallpaper, and Win+D can hide it. `Top` is always-on-top. Do not manipulate Explorer.
- `Duplicate -Id tea -Target coffee -Title 'Coffee timer'` creates independent state. Multiple views of one ID share a timer. `Export` returns just the recipe, never the encrypted connection.
- `Board` prints the supported manual pin steps. Use the Windows picker, not simulated private API calls. Choose Medium for a compact chart or map, or Large for more space. Explain that the board shows a deadline rather than a second-by-second countdown. For existing third-party widgets explain that only this provider's recipes can float.
- If Save is missing, leave the pin in place. In **Widget Canvas → Set up Win+W**, match the code on the pin, choose a non-private widget and Save. Use **… → Customize widget** on the board to see the code again. Builds through 0.4.0 lack this fallback. Don't assume the user is signed out.

Verify via `List` and the actual window; report missing displays or unavailable Board controls rather than claiming placement from a successful command.
