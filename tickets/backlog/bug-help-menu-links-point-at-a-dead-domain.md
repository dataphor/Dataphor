description: Five links in the development environment - three on its Help menu and two in its About box - open web pages at a company address that no longer exists, so each one takes the reader to a dead page or to a newsgroup reader nobody has. Point them where the project actually lives, or take out the ones with no replacement.
architecture: docs/modernization-plan.md#ws8-documentation
files: src/windows/Dataphoria/Dataphoria.cs, src/windows/Dataphoria/AboutForm.cs, src/windows/Dataphoria/AboutForm.Designer.cs
repro: static
severity: cosmetic
likelihood: normal-use
tradeoffs: Nothing breaks and no data is at risk - a reader simply lands on a dead page in their browser - and deciding what each of the five links should become (or that an item should disappear from a menu that shipped with it for twenty years) is a product call rather than a port fix, so a maintainer may reasonably leave them until someone complains.
----
# The Help menu and About box link to a company that is gone

## What is wrong

The development environment carries five links to the web, written when Alphora was selling the product:

| Where | What it opens |
|---|---|
| Help > Alphora Web Site | `http://www.alphora.com/` |
| Help > Web Documentation | `http://docs.alphora.com/` |
| Help > Alphora Discussion Groups | `http://news.alphora.com/` |
| About box, first link (*www.alphora.com*) | `http://www.alphora.com` |
| About box, third link (*news://news.alphora.com*) | `news://news.alphora.com` |

`alphora.com` is a dead domain. The project has recorded that observation once already, from a hand run of a sample form: `docs/contributing/node-type-checklist.md` notes that a sample's `htmlbox` pointed at `http://www.alphora.com` shows the browser's "navigation to the webpage was canceled" page, "that is the domain, not the control". Everything in the table above goes to the same domain or a subdomain of it, so each of the five opens a page that is not there. The `news://` one is worse than dead: it asks the machine for a newsgroup reader, which a modern Windows install does not have.

None of this is a port defect - the links worked when they were written, and the shell-execute fix (`ui-dataphoria-port`) made all five start the browser correctly again. What they start the browser *on* is the problem.

It is also now inconsistent inside one menu. `ui-dataphoria-help-points-at-the-docs` pointed Help > Documentation at the documentation the product installs, with `https://github.com/dataphor/Dataphor` as the fallback when no installed copy is there. So the Help menu has an item that reaches the real project and, two items below it, an item literally named *Web Documentation* that reaches a dead page.

## What it should do

Every link in the product either reaches something real or is not in the product. Which of the two each of the five gets is the decision this ticket is asking for; the obvious shape is:

- The two company-website links and *Web Documentation* point at the project's address, `https://github.com/dataphor/Dataphor`, the same address the Help menu's fallback and the installed documentation index already carry. If the three then point at the same page, two of the three menu items have no reason to exist and should go.
- The discussion-groups item and the `news://` link in the About box have no replacement: there is no newsgroup. Removing both is the honest answer unless the project wants to name a discussions page in their place.
- Whatever is decided, the address should live in one place rather than in five string literals. `Dataphoria.WebDocumentationUrl` is already that constant for the help fallback, and `installer/image/docs-README.md` carries the same address in prose - a grep for the address finds every site today, and it should keep doing so.

## Things a reader of this ticket should know

- The About box's **second** link, `www.icsharpcode.net`, is not part of this: it credits the code editor's authors and is a live project. Leave it.
- Removing a menu item changes nothing an application contains - no D4, no form document, no setting - so the compatibility rules do not bite here. Changing the *text* of a menu item or dropping one is still a visible change to the shipped program and owes a migration-notes entry on `docs/migration-notes/extensions-user-interface.md` under the project's own rule.
- `samples/` contains the dead address too (a sample form's `htmlbox` and `showlinkaction` point at `http://www.alphora.com`). That is sample content, not product chrome, and is deliberately out of this ticket's scope; whoever picks this up should say whether the samples deserve their own pass.
- There is no way to verify any of this without opening a browser, which is why `repro:` says `static`: the code was read and the project's own recorded observation of the dead domain was taken at its word.
