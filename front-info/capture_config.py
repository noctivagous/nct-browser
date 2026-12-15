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

# Loads per site per engine for the load-time metric. The default
# is now ONE load: the single full capture is also the timed load,
# and its value is published as-is. The median-of-3 capability is
# retained: set this to 3 (or pass --load-attempts 3 to either
# capture script) and loads two and three run timing-only, with
# loadMsMedian again the median of the attempts (published only
# when at least two attempts succeeded).
LOAD_ATTEMPTS = 1
