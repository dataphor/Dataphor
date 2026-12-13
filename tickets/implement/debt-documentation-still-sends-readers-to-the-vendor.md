description: Three places in the written documentation still tell the reader to visit, or download a kit from, the website of the company that used to sell the product, which is gone, so each is an instruction a reader cannot follow. Replace all three, and make the documentation link checker reject that address so the next one fails the build instead of waiting to be noticed.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/developers-guide/devices.md, docs/users-guide/tutorial-movie-rental.md, tools/editor-support/bbedit/README.md, tools/docs-link-check/check_links.py, tools/docs-link-check/test_check_links.py, tools/docs-link-check/README.md, tests/UI.Tests/RetiredDomainTest.cs
difficulty: easy
----
# Stop sending readers to the vendor's website, and keep it that way

Three sentences in the written documentation link to the website of the company that used to sell this product. Nothing answers there: measured 2026-12-08 the name resolves and the host redirects to a secure address whose handshake fails with no certificate at all, so each link opens a browser error. WS8's objective is documentation "complete, with working links".

Two of the three do more than link somewhere - they promise the reader a *Device Development Kit* to download. The plan ticket filed this as a decision rather than an edit, because deleting a promise and leaving the reader with nothing is one answer and a replacement sentence is another, and the call should be made deliberately. **The call is made below, and it follows what this project has already decided twice**; the reasoning is in [Why this is not a `blocked/` ticket](#why-this-is-not-a-blocked-ticket) so that the implementer and the reviewer can see it rather than re-deriving it.

All three line numbers below were re-measured at HEAD on 2026-12-13, after `bug-reference-prose-names-unshipped-devices` landed.

## The three edits

### 1. `docs/developers-guide/devices.md`, lines 30 and 32

These are two separate one-line paragraphs at the end of the *Available Devices* section, immediately before `### Memory Device`.

Line 30 reads today:

> As more devices are built, they will be included with the product. Check the Alphora website at <http://www.alphora.com> for the latest information on available devices.

Replace the whole line with:

> The list above is every device this release ships. A device added later appears in the project's repository at <https://github.com/dataphor/Dataphor> along with the rest of the source.

Line 32 reads today:

> For more information on building custom devices, refer to the Dataphor Device Development Kit, available from the Alphora website.

Replace the whole line with:

> For more information on building custom devices, refer to the [Storage Integration Architecture](storage-integration-architecture.md#summary) chapter of this guide, which describes the interfaces a device implements, and to the source of the devices listed above. The *Dataphor Device Development Kit* earlier releases pointed to was a separate offering of the company that sold this product; it is not available, and nothing in this project replaces it.

Two things make that the honest replacement rather than an invented one. `docs/developers-guide/storage-integration-architecture.md` **is** the custom-device documentation - it describes the device abstraction layer by layer (server, session, plan, cursor), the four kinds of object map, and reconciliation - and it is in this same guide, two chapters away in the *Physical Realization* part, already linked from `d4-catalog.md:1637` in exactly this form. And the kit's own content is genuinely absent from this repository: the chapter's own *Creating the Device* section (line 152) is about writing a `create device` statement in D4, not about writing a device class, so there is no page that silently covers what the kit covered. Saying the kit is unavailable is therefore a fact the reader needs, not an apology.

### 2. `docs/users-guide/tutorial-movie-rental.md`, line 72

The last sentence of the *Device Setup* paragraph reads today:

> For more information on creating custom devices and to download the Dataphor Storage Device Developer's Kit, go to <http://www.alphora.com/tiern.asp?ID=DATDEVFAQ>.

Replace that **sentence only** - the rest of line 72 is a long paragraph that `bug-reference-prose-names-unshipped-devices` has already edited and must not be touched again - with:

> For more information on creating custom devices, see the [Devices](../developers-guide/devices.md#summary) and [Storage Integration Architecture](../developers-guide/storage-integration-architecture.md#summary) chapters of the Developer's Guide.

The apostrophe in *Developer's Kit* in the current text is the curly one (U+2019), which matters when matching the sentence to replace. The tutorial already links into that guide the same way at line 122, so the relative path is proven.

A tutorial aside is the wrong place to explain what became of a vendor's product, so this one simply stops promising the kit and points at the chapter that now carries the explanation.

### 3. `tools/editor-support/bbedit/README.md`, lines 49-50

The file ends:

```
# LICENSE AND COPYRIGHT

Copyright © 2017-2017, Alphora, All Rights Reserved.

[http://www.alphora.com](http://www.alphora.com)
```

Delete the blank line 49 and the link on line 50, leaving the copyright line as the file's last line, with its CRLF. **Leave line 48 exactly as it is** - the holder, the years and the reservation of rights are the notice and are not this ticket's business.

This is the same split the project already made in the development environment's About box, where the copyright line stayed and the dead links went. What is removed here is a bare hyperlink sitting under the notice, not part of it; what it pointed at opens a browser error.

### 4. The guard: `tools/docs-link-check/check_links.py`

Nothing today would catch a fourth such link. The checker counts an external link and never fetches it, so `http://www.alphora.com` passes as cheerfully as any live address; `RetiredDomainTest` in `tests/UI.Tests` scans the product's C# and the form documents and deliberately leaves prose alone. The plan ticket found this set by grep and said the next one would be found by grep too. Close the class instead.

Add a small denylist of hosts that answer nothing, and report a link destination on one of them as an **error** rather than counting it as external:

```python
EXTERNAL_SCHEMES = ("http", "https", "mailto", "ftp")

# Hosts that answer nothing, so that a link to one is an error rather than an uncounted external
# link. The company that sold this product is gone: measured 2026-12-08 its address and its `www`
# host redirect to a secure form whose handshake fails with no certificate at all, and its `docs`
# and `news` hosts accept no connection on any port tried - so every such link opens a browser
# error. The address is still the identity of the BOP, DILX and node-type XML namespaces, which
# every form document in existence carries and which may never change; those appear in the
# documentation inside code fences and code spans, which this checker does not read as links, so
# the rule below sees addresses and never namespace names.
# NOTE: this sees the link destinations under the roots it is given, which CI gives as docs/ alone.
# A dead link in Markdown elsewhere in the tree - a tool's README, as tools/editor-support/bbedit's
# was - is not covered. If a second one turns up there, widen the CI step's roots rather than
# growing a scan of your own.
RETIRED_HOSTS = ("alphora.com",)
```

with a helper beside it that answers which retired host a destination's authority is, or is a subdomain of:

```python
def retired_host(dest):
    """The retired host a destination's authority is, or is under; None if it is on none of them."""
    match = re.match(r"^[A-Za-z][A-Za-z0-9+.-]*://([^/?#]*)", dest)
    if not match:
        return None
    host = match.group(1).rpartition("@")[2].partition(":")[0].lower().rstrip(".")
    for retired in RETIRED_HOSTS:
        if (host == retired) or host.endswith("." + retired):
            return retired
    return None
```

and the one branch it serves, in `_Checker.check_destination`, where `("external", dest)` is returned today:

```python
        if scheme:
            if scheme.group(1).lower() in EXTERNAL_SCHEMES:
                retired = retired_host(dest)
                if retired:
                    return ("error", "retired host %s, which answers nothing: %s" % (retired, dest))
                return ("external", dest)
```

Requiring the `://` authority is what keeps `mailto:` out of it - the BBEdit file's author credit is a `mailto`-shaped address and a future denylisted host must not start matching email addresses by accident. Taking the host apart rather than searching the string is what keeps a host that merely *ends in the same letters* out of it; `notalphora.com` is not the retired host and neither is `alphora.com.example.org`.

`tools/docs-link-check/README.md` documents the rules, including the sentence "External links are never fetched and never fail the check." Add the exception there, in the `--list-external` bullet's neighbourhood and in the *What is checked* list, in that file's existing voice.

### 5. `tests/UI.Tests/RetiredDomainTest.cs`, the `_sourceRoots` doc comment

That fixture's summary currently ends "the prose under `docs/` is outside both, being content a reader judges rather than something the product opens." That stops being true in this commit: a *link* in that prose is now guarded, even though prose that merely names the address is not. Rewrite that clause to say so and to name `tools/docs-link-check/check_links.py`, so that the next person sweeping the retired address meets the whole picture in the one place that was written to give it to them. **The warning the fixture exists to deliver - that the namespace names may never change - does not change and must not be weakened.** No code in the fixture changes; this is the XML doc comment only.

## Why this is not a `blocked/` ticket

The plan ticket's reading was that a sentence promising a download cannot be replaced without someone deciding what the reader should be told instead, and that an attribution footer is a different kind of question from a link. Both are right. But the decision does not need making afresh: this project has already made it, in work that has landed, and the record is in the migration notes.

- **A dead vendor link with a project-side equivalent is repointed at the project's own address.** `bug-help-menu-links-point-at-a-dead-domain` (2026-12-08) made the About box's first link open `github.com/dataphor/Dataphor`; `bug-a-sample-opens-a-web-page-that-is-gone` reseeded `Sample05`'s link action with the same address. Both are recorded in `docs/migration-notes/extensions-user-interface.md` and `docs/migration-notes/forms-and-the-windows-client.md`.
- **A dead vendor link with no equivalent is removed rather than repointed, and the absence is stated.** The same ticket deleted the About box's newsgroup link and its caption outright, the stated reason being that the project has discussions turned off - that is, it named what the project does not have instead of pointing somewhere that does not serve the purpose. That is precisely the shape the *Device Development Kit* sentence needs.
- **A copyright or attribution line is left alone.** The About box kept `© 2001-2006 Alphora. All Rights Reserved.` and the editor credit's link untouched while the dead links around them went.

Three rows, three precedents, no contradiction between them and nothing the specification is silent about. A `blocked/` ticket here would be asking a human to re-confirm a call they have already made twice.

## Edge cases & interactions

| Case | What must hold | How it is verified |
|---|---|---|
| The four XML namespace names that contain the retired address (`www.alphora.com/schemas/bop`, `…/ibop`, `http://www.alphora.com/schemas/dilx`, `http://www.alphora.com/schemas/nodetypes`) | Untouched. They are the identity of every `.dfd`, `.dfdx`, `.d4l` and `.dnt` document in existence and the compatibility rules forbid changing those formats; a sweep that rewrote one would break every form document there is | `RetiredDomainTest`'s two existing passes, unchanged and still green. The new rule cannot reach them: under `docs/` every occurrence is inside a code fence or an inline code span, which the link extractor does not read - confirmed by the checker reporting 0 errors |
| Prose that names the retired address on purpose | Still allowed. The `Look for` cells of the two migration-notes entries tell an application's owner to search their own documents for `alphora.com`, and `docs/contributing/node-type-checklist.md:90` records what `Sample05` used to seed - all of them inline code spans, none of them links | The checker run: 0 errors. Do **not** add an exception list; the rule is about link destinations, and these are not links |
| `mailto:` destinations | Never examined by the denylist. The BBEdit file's author credit is an email address, and a future entry on the list must not start matching addresses at the same host | The new test asserts a `mailto:` at a denylisted host is still counted external, not errored |
| A host that merely ends in the same letters, and an authority with userinfo or a port | `notalphora.com` and `alphora.com.example.org` are not the retired host; `http://user@www.alphora.com:8080/x` is | The new test, which is the one piece of this change with real branching and therefore the one piece that gets a test |
| `test_check_links.py` asserts exact finding counts | `FixtureTreeTest.test_external` asserts `count("error") == 6` and `count("external") == 1`, and the other cases index `docs/index.md` by line number. Put the new fixture link in a **new file** under the fixture tree rather than appending a line to `index.md`, so no line number shifts, and raise the expected error count to 7 | `python -m unittest discover -s tools/docs-link-check` |
| Ordering of the guard against the edits | They must land in **one commit**. The guard alone turns the two surviving links into CI errors; the edits alone leave the class open | The full checker run at the end of the work, not partway through |
| The installed documentation set | `docs/developers-guide/devices.md` and `docs/users-guide/tutorial-movie-rental.md` are both pages the installer ships (`installer/image/installed-docs.txt`: `users-guide/`, `developers-guide/`, `reference/`, `images/`, `glossary.md`, `bibliography.md`). Every new link must target a shipped page - which is why none of them may point into `docs/architecture/`, `docs/migration-notes/` or `docs/contributing/`, however relevant that material is | The `--installed-set` run, which is the exact invocation `.github/workflows/docs.yml` uses |
| Anchors on the new links | `#summary` must exist on both `devices.md` and `storage-integration-architecture.md` | Both have `## Summary` at line 3; the checker verifies fragments against real heading slugs |
| The BBEdit README is outside the checker's roots | Nothing guards it after this change. That is accepted, not overlooked | The `NOTE:` beside `RETIRED_HOSTS` above says so and says what to do if a second one appears. Record it as a tripwire in the handoff |
| File hygiene | `docs/developers-guide/devices.md`, `docs/users-guide/tutorial-movie-rental.md`, `tools/editor-support/bbedit/README.md` and the three files under `tools/docs-link-check/` are all **CRLF with no byte-order mark**; `tests/UI.Tests/RetiredDomainTest.cs` is **CRLF with a byte-order mark and tabs**. Measured 2026-12-13 | Assert each file's line endings and byte-order-mark state before writing it, as `0-bug-security-guide-links-to-an-uninstalled-page` did, and re-check after |
| Neighbouring tickets on the same files | `debt-memory-device-transaction-isolation` (backlog) names `devices.md` but owns the memory-device isolation paragraph at line 33, and `debt-doc-d4-examples-are-unchecked` (plan) names `check_links.py` but wants its code-fence parsing, not its destination check. Neither collides | By inspection; say so in the handoff so the reviewer need not re-check |
| `docs/README.md` and the size check | Nothing to do. The index lists pages, not sentences, and no page is added or removed; `tools/docs-size-check/check_size.py` caps only `docs/architecture/`, which this does not touch | By inspection |

## No migration note

Nothing here changes a class name, an operator, a setting, an error code, a file name or an assembly name, and no application, deployment script or C# extension can observe a sentence in the documentation or a rule in a repository-internal checker. This is the same reading `0-bug-security-guide-links-to-an-uninstalled-page` recorded for a documentation link change. The two existing entries that already cover the retired address - `docs/migration-notes/extensions-user-interface.md` for the development environment's links and `docs/migration-notes/forms-and-the-windows-client.md` for form documents - are about the product's own links and need no edit; do not extend them.

## Tests

**One new test**, in `tools/docs-link-check/test_check_links.py`: the retired-host rule, covering the host match (exact, subdomain, and the two near-misses that must not match), userinfo and a port, and `mailto:` being left alone. That is the one place in this change with branching logic.

**No other test.** The prose edits need none - the checker run *is* their reproduction, and once the rule exists, re-introducing any of the three links fails the build. The BBEdit edit and the `RetiredDomainTest` doc-comment edit are text with no behaviour behind them.

## Validation

Build first; a build is needed because `RetiredDomainTest.cs` changes, even though only its comment does.

```
dotnet build Dataphor.slnx
python tools/docs-link-check/check_links.py docs --installed-set installer/image/installed-docs.txt
python -m unittest discover -s tools/docs-link-check
dotnet test tests/UI.Tests --no-build --filter FullyQualifiedName~RetiredDomainTest
```

Baseline, measured at HEAD on 2026-12-13 before any edit: the checker printed `571 files scanned, 4300 links checked, 0 errors, 0 pending, 18 external`, exit 0, and `--list-external` showed the only two `alphora.com` destinations under `docs/` as `devices.md:30` and `tutorial-movie-rental.md:72` - which is also what confirms the BBEdit file is outside the checker's reach. The tool's own suite ran 19 tests, OK.

Expected afterwards: **0 errors** and **17 external** - the two vendor autolinks gone, the one new `github.com` autolink in `devices.md` added - and the tool's suite at 20 tests. Report the actual numbers rather than these; if the external count differs, say by how much and why before treating the run as green.

## TODO

- Re-read `docs/developers-guide/devices.md` lines 26-34 and `docs/users-guide/tutorial-movie-rental.md` line 72 at HEAD and confirm the sentences are where this ticket says, before editing anything.
- Replace lines 30 and 32 of `docs/developers-guide/devices.md` with the two paragraphs above.
- Replace the closing sentence of line 72 of `docs/users-guide/tutorial-movie-rental.md`, matching the curly apostrophe, and leave the rest of that paragraph untouched.
- Delete lines 49-50 of `tools/editor-support/bbedit/README.md`, leaving the copyright line as the last line with its CRLF.
- Add `RETIRED_HOSTS`, `retired_host(dest)` and the one branch in `_Checker.check_destination` to `tools/docs-link-check/check_links.py`, with the `NOTE:` about the roots the rule can see.
- Add the retired-host test to `tools/docs-link-check/test_check_links.py`, as a new fixture file rather than a new line in `docs/index.md`, and raise `test_external`'s expected error count.
- Document the new rule in `tools/docs-link-check/README.md`, in its existing voice.
- Update the `_sourceRoots` doc comment in `tests/UI.Tests/RetiredDomainTest.cs` to name the checker as what now guards a link in the prose, leaving its namespace warning intact and its code untouched.
- Confirm every edited file kept its line endings and byte-order-mark state.
- Run the four commands under *Validation* and record the real numbers in the handoff, with the filters used.
- In the handoff, name the BBEdit-README tripwire, and say that `debt-memory-device-transaction-isolation` and `debt-doc-d4-examples-are-unchecked` touch the same files at different sites.
