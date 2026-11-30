# Browser rendering test references

These resources are useful for comparing NCT's rendering with Chrome:

| Resource | What to use it for |
| --- | --- |
| [Web Platform Tests: CSS text](https://github.com/web-platform-tests/wpt/tree/master/css/css-text) | Focused cases for whitespace, wrapping, and line breaking—the best place to investigate differences like the `example.com` line ending. |
| [Web Platform Tests: CSS 2](https://github.com/web-platform-tests/wpt/tree/master/css/CSS2) | Individual cases for block and inline layout, floats, margins, positioning, and tables. |
| [Web Platform Tests: CSS fonts](https://github.com/web-platform-tests/wpt/tree/master/css/css-fonts) | Font selection, sizing, and related behavior that affects text measurements. |
| [Web Platform Tests: Flexbox](https://github.com/web-platform-tests/wpt/tree/master/css/css-flexbox) and [Grid](https://github.com/web-platform-tests/wpt/tree/master/css/css-grid) | Broader layout features as NCT adds support for them. |
| [MDN CSS examples](https://github.com/mdn/css-examples) | Smaller, readable demonstration pages organized around CSS features; useful for manual comparison and debugging. |
| [WPT results dashboard](https://wpt.fyi/results/css) | See how established engines perform on the same CSS tests. |

The WPT repository also has a [public live deployment](https://wpt.live/), although some tests require a harness or special server setup rather than simply displaying a meaningful page. [WPT project](https://github.com/web-platform-tests/wpt)

For our immediate issue, select a few **CSS text wrapping tests** and run them alongside a small local fixture with a bundled font and fixed width. That gives us both standards-oriented cases and one controlled page where font availability cannot obscure the line-break diagnosis.
