# Shadow DOM integration conflict record

Initial base: browser 9b391aa2606e99e9f6cfafbefcbbc8ae64e9102e, engine d592a52fbbc3999faa104ec60162fe9fb11cf044. Candidate implementation: browser 7ccb8fcd9f8b36c3260fcc9004ace547e124fe65, engine 7ea52e6b8bf17c991989260b276508246c19281b. The candidate closing report was pushed as browser ea864cd.

The engine cherry-pick applied without a textual conflict. The browser cherry-pick had two conflicted paths:

- `external/nct-layout-engine`: selected the ported engine commit based on main, preserving main's property changes and the candidate's host selector and cascade changes.
- `DomBindings.cs`: main had relocated and expanded the relevant methods, and the automatic conflict alignment crossed unrelated methods. Reapplied the candidate changes at their actual methods, preserving main's selection, animation and DOMContentLoaded handling. Combined ShadowOptions and cloning with main's document-scoped node ownership and store-qualified keys, including the two import paths; composed path uses the node's owning document.

The candidate's Checks section was renumbered from 283 to 295 as assigned by the programme. Existing main section 283 was retained. No slot distribution, `::slotted`, or slotchange firing was added.
