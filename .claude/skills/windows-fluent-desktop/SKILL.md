---
name: windows-fluent-desktop
description: Windows 11 / Fluent design rules for Viblyy Desktop (WinForms, .NET 10) — type ramp, spacing, corners, dark title bar and Mica via DWM, notification-area behaviour, and Microsoft Store screenshot requirements. Use when designing, building, reviewing or screenshotting any window, flyout, menu or icon of the Windows app in desktop/Viblyy, or preparing its Store listing images. Pair with the impeccable skill for taste and critique; this one supplies the platform facts.
---

# Windows 11 Fluent — for Viblyy Desktop

The platform facts for making `desktop/Viblyy` look and behave like a first-class Windows 11
app. Taste, hierarchy and critique come from `impeccable` (Operate mode: the visitor
completes a task, native expectations outrank expression). This file is what Microsoft
specifies, so a design is never argued from memory.

Sources, checked 2026-09-21 on learn.microsoft.com: *Typography in Windows*, *Geometry in
Windows 11*, *Materials*, *Alignment, margin, and padding*, `DWMWINDOWATTRIBUTE`,
*Notification Area* (Win32 UX guide), *App screenshots, images, and trailers for MSIX app*.

## The app it applies to

- WinForms, `net10.0-windows10.0.19041.0`, minimum OS 10.0.18362 (1903). Tray app today
  (`TrayApp.cs`); every word it shows lives in `TrayText.cs` so it can be tested — keep that
  split for any window: text in a pure static class, controls elsewhere.
- Brand tokens are the extension's (`extension/src/ui/theme.css`, `site/site.css`). Dark:
  `--bg #0b0f17`, `--surface #141b2b`, `--surface-2 #1b2436`, `--line #232d42`,
  `--text #eaeef6`, `--text-2 #a2adc2`, `--text-3 #8590a6`, brand navy `#2e2a5d`,
  `--brand-ink #9895bb`, `--play #34d399`. Don't invent colours; a new one needs a reason
  and a contrast number.
- **Honesty rule.** The window shows only what the app actually knows (`TrackerView`,
  `SessionInfo`, `Autostart`, `ClaudeCodeHooks`). The Store screenshots are taken of this
  window, and Store policy and `docs/store-listing.md` both treat a claim the product does
  not keep as a defect.

## Typography — Segoe UI Variable

One font. `Segoe UI Variable` (Text optical size for ≤ 18, Display for ≥ 20); fall back to
`Segoe UI` on Windows 10. Weights: Regular for text, **Semibold** for titles — never Bold,
never italic. Sentence case everywhere, including titles and buttons. Left-aligned.

| Style | Size / line height (epx) | Weight |
|---|---|---|
| Caption | 12 / 16 | Regular |
| Body | 14 / 20 | Regular |
| Body strong | 14 / 20 | Semibold |
| Body large | 18 / 24 | Regular / Semibold |
| Subtitle | 20 / 28 | Semibold |
| Title | 28 / 36 | Semibold |
| Title large | 40 / 52 | Semibold |

Floors: 12 px Regular, 14 px Semibold — smaller is illegible in some languages. 50–60
characters per line for prose. Truncate with an ellipsis where the container has no clear
edge; clip where it does.

WinForms: sizes are in points at 96 DPI → `px × 0.75` (14 px = 10.5 pt, 12 px = 9 pt,
20 px = 15 pt, 28 px = 21 pt). Set `AutoScaleMode = Dpi` and
`Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)` so epx stay epx on 150 % screens.

## Geometry and spacing

- **Everything on a 4 epx grid** — sizes, margins, padding.
- Corner radius: **8** for the window and anything transient (flyout, menu, dialog);
  **4** for in-page controls (buttons, list backplates, text boxes) and bars (progress,
  slider, scrollbar); **0** where two straight edges meet, and on a snapped or maximised
  window. Settings-style cards use the control radius (4, as WinUI SettingsCard does); pick one for cards and keep it.
- Gutters: **24 epx** page margin at widths ≥ 640, **12** below. Typical rhythm inside:
  4 between label and its caption, 8 between related controls, 12–16 between rows,
  24–32 between sections.
- Minimum hit target 32 × 32 epx for mouse; 40 for anything touch might hit.

## Materials and the title bar (Win32 / WinForms)

Windows 11 draws the frame; ask it for the right one with `DwmSetWindowAttribute`
(`dwmapi.dll`) after the handle exists (`OnHandleCreated`):

| Attribute | Value | Set to | Min build |
|---|---|---|---|
| `DWMWA_USE_IMMERSIVE_DARK_MODE` | 20 | `TRUE` in dark | 18985 (earlier builds used 19) |
| `DWMWA_WINDOW_CORNER_PREFERENCE` | 33 | `DWMWCP_ROUND` = 2 | 22000 |
| `DWMWA_BORDER_COLOR` | 34 | COLORREF, or `0xFFFFFFFE` for none | 22000 |
| `DWMWA_CAPTION_COLOR` | 35 | COLORREF of `--bg` so the caption joins the page | 22000 |
| `DWMWA_TEXT_COLOR` | 36 | COLORREF of `--text-2` | 22000 |
| `DWMWA_SYSTEMBACKDROP_TYPE` | 38 | 2 Mica · 3 Acrylic · 4 Mica Alt · 1 none | 22621 |

COLORREF is `0x00BBGGRR`. Every call can fail on older builds — ignore the HRESULT, the
window must look right without it (solid `--bg` is the fallback, not a bug).

Materials: **Mica** is the base layer of a long-lived main window, tinted by the wallpaper,
with its own active/inactive state. **Acrylic** is only for transient light-dismiss
surfaces (menus, flyouts). **Smoke** dims what sits under a modal. Mica in WinForms needs a
transparent client area, which WinForms' opaque painting fights; for Viblyy prefer a solid
`--bg` with the caption colour matched — it screenshots identically on every wallpaper,
which the Store images need anyway. Revisit only with a measured reason.

Keep the system caption buttons (minimise / maximise / close). A custom-drawn title bar
must reproduce snap layouts, hover states and keyboard behaviour; not worth it here.

## Notification area — how a tray app earns a window

From the Win32 guidelines, still current in principle:

- **Left click shows what the user most likely wants** — for Viblyy, the status window.
  Nothing happening on left click reads as a frozen icon. **Right click** shows the
  context menu. Act on mouse up.
- A small window opened from the icon appears **near the notification area**; a full
  window may centre on the default monitor. Pick one and be consistent.
- Context menu order: *Open Viblyy* first and **bold** (the default), then state toggles
  with check marks (never relabelled to show state), then *Options*/settings, then *Quit*.
  Remove, don't disable, items that don't apply. No *About*.
- Closing the window does not quit — the icon stays, and the window should say so once.
  Quit is explicit and puts the music back first (already true in `TrayApp.Quit`).
- Tooltip format: `Viblyy — <status summary>`, no instructions, no version, 127 chars max
  (`TrayText.TooltipMax`).
- Icon: recognisable silhouette, 16/20/24 px variants; no pure red/yellow/green in the base
  icon — those are reserved for status overlays, bottom-right, one at a time. No flashing,
  no long-running animation.
- Windows 11 puts new icons in the overflow and apps cannot promote themselves — the
  window (or a Start-menu launch) must be a first-class way in, not only the icon.

## Status colour

Status is carried by **text first, colour second** — every coloured pill has a word
("Working", "Answered", "Waiting for approval"). Green `--play` = music at full / working;
brand-ink lavender = music down / answered; amber = needs the user. Check each pair
against its ground at 4.5:1 (text) or 3:1 (large text, control boundaries).

## Microsoft Store screenshots

- PNG, **≥ 1366 × 768** (up to 3840 × 2160), landscape or portrait, ≤ 50 MB. 1 required,
  up to 10 desktop; Microsoft suggests 4+ (5–8 ideal).
- Keep critical content in the **top two-thirds** — the Store may overlay text on the
  bottom third.
- Microsoft's guidance says not to add logos, icons or marketing text. It is guidance, not a
  certification rule: Wispr Flow's listing (checked 2026-09-21) is eight pure marketing
  composites. Viblyy's chosen middle: a short headline in the top band over the **real**
  window or flyout, scaled, like the Chrome shots in `store/screenshots/`. The headline must
  be true of the product as shipped ("Claude Code takes one paste", not "one click").
  Captions (≤ 200 chars) still go in the listing field.
- Avoid extremely light or dark frames or high-contrast stripes that fight the overlay —
  a dark window on a mid-tone wallpaper or neutral backdrop, not on pure black.
- Capture at 100 % and 150 % scale and check both; the Store shows the image scaled down,
  so body text under 14 px becomes illegible — the status line must read at thumbnail size.
- Everything shown must be reachable in the shipped app with real (or realistically
  staged) sessions — no mocked states the product cannot enter.

## Checklist before calling a window done

1. Every size, margin and padding a multiple of 4; type only from the ramp.
2. Dark frame + caption colour set; corners 8 on the window, 4 on controls.
3. Works at 100 / 125 / 150 / 200 % scale and at the minimum window size without clipping.
4. Keyboard: Tab order matches reading order, visible focus ring, Esc closes, Enter
   activates the default. Screen-reader names on every control (`AccessibleName`).
5. Every word in `TrayText` (or its window equivalent) with a test; no string built inside
   a control.
6. Light mode considered — either supported via `SystemColorMode` detection or a recorded
   decision that the app is dark-only like the site.
7. Nothing on screen the app does not actually know.
