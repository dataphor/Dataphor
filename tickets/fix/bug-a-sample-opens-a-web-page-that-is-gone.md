description: One of the shipped samples points its embedded web browser, and the example link beside it, at the web address of the company that used to sell the product. Nothing answers there any more, so anyone working through the samples sees a browser error page where the sample means to show a web page working.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: samples/Sample.Components/Documents/Sample05.dfd, samples/Sample.Components/Documents/Sample05Docs.dfd, docs/contributing/node-type-checklist.md
repro: verified
severity: cosmetic
likelihood: normal-use
tradeoffs: The sample still demonstrates the two controls - the browser draws an error page rather than nothing - and choosing what a sample should point at is a small design question that a maintainer may not think worth opening for a sample nobody has complained about.
----
# A sample's web browser and example link open a page that does not exist

## What a reader sees

`Sample05` in the components sample library is the one that demonstrates two things: an action that opens the machine's browser at a URL, and a control that embeds a web page inside the form. Both are set up pointing at the address of the company that used to sell Dataphor. That company is gone and nothing answers at the address - measured 2026-12-08, the name resolves and the host redirects to a secure address whose handshake fails with no certificate at all - so the embedded control draws Internet Explorer's *Navigation to the webpage was canceled* page, and the link opens a browser error.

`docs/contributing/node-type-checklist.md` already records this from a by-hand pass, in the `htmlbox` row: the control itself is fine, and the same control pointed at a local `file:` URL written beside the form rendered the page properly - heading, paragraph and inline style. So this is the sample's content, not the port.

Five places carry the address between the two documents:

- `Sample05.dfd` - the `htmlbox` element's `url` attribute, and twice in the form's own D4 expression, which seeds the two columns the sample's buttons copy into the two controls.
- `Sample05Docs.dfd` - twice in the explanatory `statictext` panes, which tell the reader in prose that the action and the control "default to" that address.

## The question to settle first

**What should a sample's example URL be?** That is the decision this ticket needs and the reason it is not a find-and-replace. Three answers, with what each costs:

- **A local `file:` URL the sample writes beside itself.** Demonstrates both controls with no network at all, which is how the checklist's own probe exercised the control, and it keeps working on a machine with no internet. It means the sample has to produce the file, which is more sample than there is today.
- **The project's own address on the web**, `https://github.com/dataphor/Dataphor`, which is where the development environment's About box now points. One edit, nothing new to build, and it fails the same way as today on a machine with no network.
- **Leave the browser control pointing at nothing and change only the prose.** Honest, and the weakest: a sample of an embedded browser that embeds nothing is not a sample.

Whichever is chosen, the prose in `Sample05Docs.dfd` has to match, and the `htmlbox` row of `docs/contributing/node-type-checklist.md` needs its parenthetical about the dead address removed in the same change.

## What is deliberately not in scope

The `xmlns:bop="www.alphora.com/schemas/bop"` attribute at the top of each of these documents, and of every other form document in every deployment. That is the identity of the document format, not an address, and changing it would break every form document in existence - `RetiredDomainTest` in `tests/UI.Tests` carries that warning for the C# side of it.
