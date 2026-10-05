# The release test

A run through both products by hand, before every upload to either store. About 40
minutes.

The automatic tests (`tools/verify-*.mjs`, `Viblyy.Tests`) hold the logic, one piece at a
time, against stubs. They cannot hold the whole: a package installed from the Store, hooks
in a real `settings.json`, Chrome finding the app through the registry, a player whose
volume Windows keeps between runs. The launch review of 2026-09-25 found two faults there
that no test could see. A crash left the music at 15 % for good, and an uninstall left
hooks behind that called an exe that was gone. This list walks through the moments where
those two showed, and it would have found both. Anything the next review finds belongs in
it as a step.

Run it on the build that goes up: the `viblyy-msix` artifact (the development identity, to
install by hand) and the `vibly-extension` artifact of the same commit. After the Store
has published, install from the Store once more and repeat section 1.

## 0. Before you start

- [ ] `tools/verify-*.mjs` pass, and the desktop workflow is green on the commit.
- [ ] The version numbers are bumped: `version` in `extension/manifest.json`, and
      `tools/pack-msix.ps1 -Version` higher than the last upload and ending in `.0`.
- [ ] `winver` says Windows 10 1903 (build 18362) or later. Once a release, run it on
      Windows 10 as well as Windows 11: the link with Chrome worked on 11 and was missing
      on 10 until 2026-09-25.
- [ ] Nothing left from an earlier run. Each of these should be absent, and the file
      should mention no `viblyy`:
      - `HKCU\Software\Viblyy`
      - `HKCU\Software\Google\Chrome\NativeMessagingHosts\com.viblyy.desktop`
      - `%USERPROFILE%\.claude\settings.json`
- [ ] A player outside the browser (the Spotify app) and one in a Chrome tab (YouTube
      Music or open.spotify.com), both at a volume you can recognise, e.g. 80 %.

## 1. Install the app

- [ ] Install the package. Start **Viblyy** from the Start menu: the window opens on the
      welcome, and the icon is in the notification area.
- [ ] Quit and start it again: no second icon, and the window comes up again.
- [ ] Turn on *Start with Windows*. Windows lists Viblyy under Settings > Apps > Startup.

## 2. Claude Code

- [ ] Settings > **Connect Claude Code**. It says *Connected*, `settings.json` has the
      six hooks (`ClaudeCodeHooks.cs`), and `settings.json.before-viblyy` is the file as it was.
- [ ] Play the Spotify app. Send a message in Claude Code. When the answer is done the
      music goes down to *Turn down to*, and it comes back up when you send the next one.
- [ ] The window shows who answered, the dip in the curve, and *Connected · last signal …*.
- [ ] Ask for something that needs permission (a command it must ask to run). While it
      waits for you, the music is down. Approve it, and the music comes back up.
- [ ] *What to do* > **Pause**: the next answer pauses Spotify, and your next message plays
      it again. Set it back to **Turn down**.

## 3. Claude Desktop

- [ ] An answer in the Claude desktop app turns the music down, and your next message
      brings it back up.
- [ ] The same with the Claude window minimised.

## 4. The extension, and the way to the link

- [ ] Load the extension (Load unpacked on `vibly-extension`, or the Store package).
- [ ] The popup shows **Link with Viblyy Desktop**. Its cross hides it, and it stays hidden
      when the popup is opened again. Undo this for the next step: remove
      `vibly/desktop-invite-hidden` from the extension's storage, or reinstall.
- [ ] Click it. Settings opens at the switch, which is ringed and has the focus.
- [ ] Turn the switch on. Chrome asks for permission, the extension restarts once, and
      Settings opens again saying *On: music in your other apps moves…*
- [ ] The popup has the *Viblyy Desktop* mark by the name, and *Working in Viblyy Desktop*
      in place of its controls. The invite is gone. **Open Viblyy Desktop** opens the window.
- [ ] The app's *Music in Chrome* row says *Linked*.

## 5. Both ways

- [ ] An answer on claude.ai in Chrome turns down the Spotify app as well as the tab.
- [ ] An answer in Claude Code turns down the music in the Chrome tab.
- [ ] *Pause* chosen in the app pauses the tab for Claude Code's answers too.
- [ ] Quit the app. Within a minute the popup has its own controls back, and the tab
      still follows claude.ai.

## 6. Pause

- [ ] Tray > **Pause Viblyy** > *For 1 hour*. The icon changes, and an answer moves nothing.
- [ ] **Resume Viblyy**. The next answer turns the music down again.
- [ ] While the music is down, **Music back up now** brings it back up.

## 7. A crash while the music is down

The first fault from the launch review.

- [ ] Let an answer turn the Spotify app down. End `viblyy.exe` in Task Manager.
- [ ] Spotify stays at the low level. That is Windows keeping the volume, not the fault.
- [ ] Start Viblyy again. Within a few seconds Spotify is back at 80 %.
- [ ] Do it once more, and move Spotify's own volume before the restart. This time Viblyy
      leaves it where you put it.

## 8. Uninstall

The second fault from the launch review.

- [ ] Settings > **Disconnect**. `settings.json` no longer mentions `viblyy`, and
      everything else in it is as before.
- [ ] Uninstall Viblyy from Settings > Apps.
- [ ] A message in Claude Code gives no hook error.
- [ ] The extension's Settings says *On, but Chrome can't find Viblyy Desktop yet.* The
      steps are there, with **Check again** and **Microsoft Store**.
- [ ] Turn the switch off. The popup's controls work, and claude.ai still turns the tab
      down.

## Recording the run

One line per run, the newest first. Anything that failed becomes an issue before the
upload, and a step here if nothing else would find it again.

| Date | Extension | App | Windows | Chrome | Result |
|---|---|---|---|---|---|
| | | | | | |
