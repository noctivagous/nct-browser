# Web standards and test references

These sources define or test browser-observable behavior. They are references for implementation decisions, not a requirement to implement every feature at once. Standards evolve; record the versions or dates used when writing a conformance test.

| Resource | Architectural decisions it informs |
| --- | --- |
| [HTML: navigation and session history](https://html.spec.whatwg.org/multipage/browsing-the-web.html) | Navigation lifetime, history, document replacement, and related browsing contexts. |
| [HTML: web application APIs and event loops](https://html.spec.whatwg.org/multipage/webappapis.html) | Tasks, microtasks, scripting contexts, timers, and scheduling. |
| [DOM Standard](https://dom.spec.whatwg.org/) | Live document trees, mutations, node identity, events, and traversal. |
| [Fetch Standard](https://fetch.spec.whatwg.org/) | Browser request behavior and networking policy. |
| [Web IDL](https://webidl.spec.whatwg.org/) | How web interfaces are described and exposed to JavaScript. |
| [CSS specifications](https://www.w3.org/Style/CSS/specs.en.html) | Cascade, computed values, formatting, layout, and painting. |
| [Web Platform Tests](https://web-platform-tests.org/) | Tests of observable behavior across implementations. |

The [architecture discussion](architecture_discussion.md) relates these standards and browser-engine references to NCT's own boundaries. The [Web IDL plan](web-idl-bindings.md) covers binding generation and coverage tracking.

The [Google Search compatibility matrix](google-search-standards-matrix.md) maps each proposed investigation step and capability to these standards, existing NCT status, and the evidence needed for implementation and testing.
