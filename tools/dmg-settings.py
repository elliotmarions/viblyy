# The window the disk image opens in, for dmgbuild (tools/make-dmg.sh). Finder shows a disk
# image the way its .DS_Store says; Apple's way to make one is to arrange the window in Finder
# on a screen, which the runner does not have. dmgbuild writes the .DS_Store directly, so the
# layout is text here instead of a hand arranging icons.
#
#   dmgbuild -s tools/dmg-settings.py -D app=<Viblyy.app> -D icon=<AppIcon.icns> Viblyy out.dmg
#
# The app on the left, Applications on the right, and dmgbuild's own arrow between them: the
# one thing to do with the window is drag the one onto the other.
import os.path

app = defines["app"]  # noqa: F821 (dmgbuild provides `defines`)
name = os.path.basename(app)

format = "UDZO"
filesystem = "HFS+"
files = [app]
symlinks = {"Applications": "/Applications"}
# The volume's own icon, in Finder's sidebar and on the desktop while it is mounted.
icon = defines.get("icon")  # noqa: F821

background = "builtin-arrow"
# builtin-arrow is a fixed 640 x 240 picture with the arrow centred at y 120 (dmgbuild's
# resources/builtin-arrow.tiff), so the window is that size (280 with the title bar) and the
# icons sit on the arrow's line. A taller window left the arrow above the icons (CI, 2026-09-29).
window_rect = ((200, 120), (640, 280))
default_view = "icon-view"
show_toolbar = False
show_status_bar = False
show_sidebar = False
show_pathbar = False
show_tab_view = False
show_icon_preview = False

icon_size = 128
text_size = 13
arrange_by = None
icon_locations = {
    name: (140, 120),
    "Applications": (500, 120),
}
# No hide_extensions: it hides ".app" by setting Finder information on the bundle, and codesign
# --strict then refuses the app as carrying "detritus" (CI, 2026-09-29). Finder hides the
# extension of an app anyway.
