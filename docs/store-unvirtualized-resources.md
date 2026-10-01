# unvirtualizedResources: what the Store was told

Partner Center turned down the `unvirtualizedResources` restricted capability on the first
submission (2026-10-01) and asked for four things: the function that needs it and why less
is not enough, how its scope is kept small, the safeguards, and what happens to
unvirtualized files and keys at an uninstall. The build that answers them is Viblyy Desktop
1.0.3: preferences moved into LocalState, and Settings has a *Before you uninstall* row.
The reasons behind it are in `docs/desktop.md`, under "The packaged app (MSIX)".

The text below goes in the restricted-capability justification box in Partner Center
(Submission > Properties > Restricted capabilities), as it is.

---

**Why Viblyy needs unvirtualizedResources**

Viblyy is a tray app that turns the user's music down while an AI assistant (Claude, ChatGPT)
answers. It works together with our own Chrome extension, "Viblyy" on the Chrome Web Store,
so that music playing in a browser tab is handled too. The extension talks to the desktop
app through Chrome Native Messaging, which is the only way Chrome lets an extension reach a
local program.

Chrome finds a native messaging host only through one registry value:
`HKCU\Software\Google\Chrome\NativeMessagingHosts\com.viblyy.desktop`, whose default value
is the full path of a JSON host manifest (Microsoft Edge and Brave read the same key). Chrome
is not packaged, so it reads the real HKCU. In an MSIX package, a write to HKCU goes into the
package's private hive by default, where Chrome never looks, and the extension reports that
the app is not installed.

We tried the less privileged options first:
- With no virtualization setting, the key lands in the private hive on every Windows version,
  as described above.
- `virtualization:ExcludedKeys` with only this one key is Windows 11 and later. On Windows 10
  the key still went into the private hive, and the link did not work.
- So the package uses `desktop6:RegistryWriteVirtualization = disabled`, which works from
  Windows 10 1903, and that requires `unvirtualizedResources`. We do not use
  `desktop6:FileSystemWriteVirtualization`, so file writes stay virtualized.

**How the scope is kept small (least privilege)**

- The packaged app writes exactly one value outside its package: the key above, holding one
  REG_SZ value, the path of the host manifest (a few hundred bytes). Nothing else, no
  executable path and no user data.
- Every other piece of state lives inside the package, so Windows deletes it at an uninstall:
  - the preferences, in `LocalState\settings.json`
  - the sign-in tokens, encrypted with DPAPI
  - the log
  - the host manifest itself
- Before this build the preferences were under `HKCU\Software\Viblyy`. We moved them into
  LocalState so that they are no longer written outside the package.
- The value is written only when it differs from what is already there, and it is written
  only by the app's own tray process. The app never deletes or changes any other key, and it
  never reads or writes another program's settings in the registry.
- The manifest the key points to is in the package's LocalState. It names the app's
  execution alias (`%LOCALAPPDATA%\Microsoft\WindowsApps\viblyy.exe`) and allows only our
  two extension IDs (`allowed_origins`), so no other extension or website can start the host.

**Safeguards against misuse or harm**

- The key is the standard documented mechanism Chrome uses for native messaging, under our
  own unique host name `com.viblyy.desktop`. It cannot change how Chrome or any other
  program behaves.
- Chrome starts the host only when our extension asks for it, and only for the extension IDs
  in the manifest.
- The host talks to the tray app over named pipes that only the current user can open
  (`PipeOptions.CurrentUserOnly`). It passes on small messages, such as "an answer has
  started", and never sends page content, page addresses or conversation text.
- The app has no elevation and touches only HKCU, never HKLM. It runs as the signed-in
  user.

**What happens at an uninstall**

- **Files:** the app writes no unvirtualized files under AppData. Because file-system
  virtualization stays on, everything it keeps is in the package's LocalState, and Windows
  deletes it with the package.
- **The single registry value:**
  - *Removed by the user before uninstalling.* Settings > About > *Before you uninstall* >
    *Clean up* deletes the key and the manifest, then quits the app. It deletes the key only
    while the key still points at this package's manifest. The same button also removes the
    hooks the user may have added to Claude Code's settings file, which is a user file
    outside AppData and so is never virtualized. Our privacy policy
    (https://viblyy.com/privacy) and support page (https://viblyy.com/support#remove) tell
    users to press it before uninstalling.
  - *If the user uninstalls without it.* Windows does not run app code at an MSIX uninstall,
    so the value stays. It is inert: it points at a manifest inside the package's LocalState,
    which the uninstall has deleted. Chrome then finds no manifest and starts nothing, and the
    extension shows "Viblyy Desktop not found". It holds no personal data and is a few
    hundred bytes. If the app is installed again, it writes the same value over it. The privacy
    policy names the exact key so that users can also delete it with the Registry Editor.

How to test: install the package, open Viblyy's Settings, and look under About for *Before
you uninstall*. Pressing *Clean up* removes `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.viblyy.desktop`,
which you can check with `reg query`. Without the Chrome extension, the app's other features
work the same.

---

## Before resubmitting

- The version is 1.0.3 (`tools/pack-msix.ps1`, `desktop/Viblyy/Viblyy.csproj`). Build the package and test *Clean up* on Windows 10 and
  Windows 11: the key and manifest gone, Claude Code's hooks gone, and the app closed.
- The privacy policy and the support page say *Clean up*. Check that both are live on
  viblyy.com (`node tools/check-published-privacy.mjs`) before the submission goes in,
  because the reviewer may open them.
