"""Shared capture configuration for the front-info capture scripts.

capture.py (Chrome) and capture_nct.py (NCT Browser) both import
these constants, so the two engines are always captured at the
same window size in the same screenshot mode: the comparison is
only meaningful when both sides frame the page identically.

SCREENSHOT_MODE is "viewport": each screenshot shows exactly the
1280x800 layout viewport -- the region visible on load, before
any scrolling -- which is what Chrome's capture has always
produced and what the NCT capture produces with
--screenshot-mode viewport (Checks section 172).
"""

CAPTURE_WIDTH = 1280
CAPTURE_HEIGHT = 800
SCREENSHOT_MODE = "viewport"
