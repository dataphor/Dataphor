description: When a screen shares another screen's data and that data could not be loaded, or was never given a query, the screen should load its own data as it did in version 3.1, instead of showing nothing.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/client/Frontend.Client/Data.cs, tests/UI.Tests/SourceSurrogateTest.cs, docs/migration-notes/forms-and-the-windows-client.md, tools/docs-migration-notes/pages.tsv, docs/architecture/frontend.md
difficulty: easy
repro: verified
severity: wrong-result
likelihood: unusual
----
# Sharing a data source that has no data shows nothing

A form element with `sourcelinktype="Surrogate"` makes one form's source (the *sharing* source) take its data from another source (the *shared* source): the client sets `Source.Surrogate`. The sharing source normally has a query of its own, for when there is nothing to share.

## Cause

`Source.InternalUpdateView` in `src/client/Frontend.Client/Data.cs` decides by `(_surrogate != null) && _surrogate.Enabled`. In 3.1 a source turned its own `Enabled` off when its query failed to open and when it was activated with no expression, so that test sent the sharing source to its own query. The running client no longer writes `Enabled` (`bug-form-designer-save-writes-the-forms-runtime-state`), so the sharing source now sees an enabled source and shares its missing view.

## Reproduced

On 2026-12-24, with the tests below on a running form over a hosted server: with the shared source's query naming a missing table, and with the shared source having no query, the sharing source's `DataView` was null.

## Fix

A shared source can lack a view for two reasons that need different answers, and neither `Enabled` nor `Active` tells them apart:

- It tried and has nothing: the open failed, or there is no expression. The sharing source opens its own query.
- It has not tried yet, because its form is still starting. The sharing source waits; `OnUpdateView` tells it when the view arrives. `Active` cannot show this: all sources of a form become active first, and only then does each open its view, in document order.

So `Source` records the first case in a private field, `_hasNothingToShow`. Only `InternalUpdateView` writes it: cleared at the start, set when there is no expression, and set in the `catch` around the open **before** `OnUpdateView` is raised, because the sharing source decides inside that event. `Enabled` is not written.

Two deliberate limits:

- The field is private to `Source` and `ISource` is unchanged, since a new interface member would break extensions that implement it. For an `ISource` that is not a `Source`, `Enabled` alone decides, as today.
- The field is not cleared when a form closes. A source that failed and whose form has closed still counts as having nothing, which is what 3.1's switched-off `Enabled` meant.

The `NOTE:` at the condition goes away: the question it asks is answered by this change.

## What was tried

The patch below was applied, built in Debug and tested, then taken out again; the tree holds none of it.

| Code | Result |
|---|---|
| Unfixed | both cases of `ASharingSourceOpensItsOwnViewWhileTheSharedOneHasNone` fail; the other 3 tests in the fixture pass |
| Testing only whether the shared source has a view | `ASharingSourceWaitsForASharedOneThatHasNotOpenedYet` fails: the sharing source opened its own view first |
| The patch | all 5 pass. `FormSaveRuntimeStateTest` and `SourceActionReferenceTest` passed with it too (33 tests with this fixture) |

The test part of the patch also moves the existing `ASharingSourceClosesItsOwnView` onto a shared helper, `OnAForm`. Its assertions are unchanged.

## Differences from 3.1 that remain

Both come from the earlier `Enabled` change and are read from the code, not tested:

- A sharing source with no query of its own shows the shared data. In 3.1 it switched itself off when its form opened and showed nothing.
- A shared source that failed can be given a working query later, and the sharing source then switches to it. In 3.1 the failed source stayed off.

The existing surrogate entry in `docs/migration-notes/forms-and-the-windows-client.md` (search for `sourcelinktype`) says neither. Add a sentence for them there.

## TODO

- Apply the patch. It is stored with LF line endings and both files are CRLF, so save it to a scratch file, run `git apply --ignore-whitespace <file>`, then `unix2dos` on the two files. `SourceSurrogateTest.cs` has a byte-order mark and `Data.cs` has none; keep both that way.
- Read the patch as a proposal, not as reviewed code.
- Extend the migration note, update its line in `tools/docs-migration-notes/pages.tsv`, and run `python tools/docs-migration-notes/check_notes.py` and `python tools/docs-size-check/check_size.py`.
- `docs/architecture/frontend.md`, the paragraph "A published member has one meaning", describes what replaced the `Enabled` writes. The page is at 1,485 of its 1,500 words, so mention the new field only if you can shorten the paragraph to fit; otherwise leave the page alone, as the comments in the code cover it.
- Build `Dataphor.slnx`, then run `dotnet test tests/UI.Tests --no-build --filter "FullyQualifiedName~SourceSurrogateTest|FullyQualifiedName~FormSaveRuntimeStateTest|FullyQualifiedName~SourceActionReferenceTest|FullyQualifiedName~FormActivationRoundTripTest"`.

## Patch

```diff
diff --git a/src/client/Frontend.Client/Data.cs b/src/client/Frontend.Client/Data.cs
index 63a9a6cd..1d31cb09 100644
--- a/src/client/Frontend.Client/Data.cs
+++ b/src/client/Frontend.Client/Data.cs
@@ -1131,8 +1131,28 @@ namespace Alphora.Dataphor.Frontend.Client
 		
 		public event EventHandler OnUpdateView;
 
+		/// <summary>
+		/// True when the last attempt to build a view ended with none: the open failed, or there was no expression. False
+		/// while the source has not tried yet, which is what a source sharing this one has to tell apart from it.
+		/// </summary>
+		private bool _hasNothingToShow;
+
+		/// <summary>
+		/// Whether to show the surrogate's data rather than open a view of our own. A surrogate that has no view because
+		/// it has not opened yet is still shared: it raises OnUpdateView when it does open, and a query opened here in the
+		/// meantime would run, with any BeginScript, for nothing.
+		/// </summary>
+		private bool ShouldShareSurrogate()
+		{
+			if ((_surrogate == null) || !_surrogate.Enabled)
+				return false;
+			Source surrogate = _surrogate as Source;
+			return (surrogate == null) || !surrogate._hasNothingToShow;
+		}
+
 		protected virtual void InternalUpdateView()
 		{
+			_hasNothingToShow = false;
 			ClearDataView();
 
 			// A disabled source and a source with nothing to open are different things.  Enabled is the author's
@@ -1142,14 +1162,7 @@ namespace Alphora.Dataphor.Frontend.Client
 			// rest of the session and dead in the document the designer saved.
 			if (Enabled)
 			{
-				// NOTE: the one remaining reader of a source's Enabled flag, and it now means only what the author
-				// wrote: a surrogate whose own open failed stays enabled with a null view, so this source shares that
-				// null view where it used to fall through and open its own.  Nothing in the repository can reach it -
-				// re-measured 2026-12-13, all 29 sourcelinktype attributes in the 52 form documents and their 24
-				// customizations say Detail.  If a surrogate link is ever used, decide here whether sharing a source
-				// that has no view should mean sharing nothing (this) or opening one of our own (test the view, not
-				// the flag), and write the choice down.
-				if ((_surrogate != null) && _surrogate.Enabled)
+				if (ShouldShareSurrogate())
 					DataSource.DataSet = _surrogate.DataView;
 				else if (_expression != String.Empty)
 				{
@@ -1185,6 +1198,7 @@ namespace Alphora.Dataphor.Frontend.Client
 							// form the designer may save: the view is gone - which is the state every consumer of a source
 							// actually reads - and the form is told the view changed.  A later property set on this source
 							// therefore retries the open rather than silently doing nothing.
+							_hasNothingToShow = true;
 							ClearDataView();
 							if (OnUpdateView != null)
 								OnUpdateView(this, null);
@@ -1197,6 +1211,8 @@ namespace Alphora.Dataphor.Frontend.Client
 						throw;
 					}
 				}
+				else
+					_hasNothingToShow = true;
 			}
 
 			// call onupdateview
diff --git a/tests/UI.Tests/SourceSurrogateTest.cs b/tests/UI.Tests/SourceSurrogateTest.cs
index 4361d11b..b65e9bcb 100644
--- a/tests/UI.Tests/SourceSurrogateTest.cs
+++ b/tests/UI.Tests/SourceSurrogateTest.cs
@@ -4,6 +4,7 @@
 */
 
 using System;
+using System.Collections.Generic;
 using System.Threading;
 
 using NUnit.Framework;
@@ -77,17 +78,19 @@ namespace Alphora.Dataphor.UI.Tests
 			}
 		}
 
-		/// <remarks>
-		/// The second half disables the shared source while it is linked, which is the one way a linked source comes to
-		/// open a view of its own.
-		/// </remarks>
-		[Test]
-		public void ASharingSourceClosesItsOwnView()
+		/// <summary>
+		/// A running form over a hosted server, holding the source <c>Sharing</c> and then the source <c>Shared</c>, so
+		/// that <c>Shared</c> is the later of the two to open.
+		/// </summary>
+		/// <param name="sharedAttributes">What <c>Shared</c> says besides its name.</param>
+		/// <param name="beforeOpening">Runs on the loaded form before it is opened. May be null.</param>
+		/// <param name="whileOpen">Runs on the open form.</param>
+		private static void OnAForm(string sharedAttributes, Action<ISource, ISource> beforeOpening, Action<ISource, ISource> whileOpen)
 		{
-			const string Document =
+			string document =
 				"<interface xmlns:bop=\"www.alphora.com/schemas/bop\" bop:name=\"Probe\" text=\"Probe form\">\r\n" +
-				"  <source bop:name=\"Shared\" expression=\"TableDee\" />\r\n" +
 				"  <source bop:name=\"Sharing\" expression=\"TableDum\" />\r\n" +
+				"  <source bop:name=\"Shared\" " + sharedAttributes + " />\r\n" +
 				"  <column bop:name=\"Root\"><statictext bop:name=\"Text\" text=\"Probe\" /></column>\r\n" +
 				"</interface>";
 
@@ -102,29 +105,14 @@ namespace Alphora.Dataphor.UI.Tests
 					try
 					{
 						NodeTypeTable nodeTypes = NodeTypes.Load();
-						INode root = (INode)new Deserializer(nodeTypes).Deserialize(Document, nodeTypes.CreateInstance("FormInterface"));
+						INode root = (INode)new Deserializer(nodeTypes).Deserialize(document, nodeTypes.CreateInstance("FormInterface"));
 						root.Owner = host;
-						host.Open();
-
 						ISource shared = (ISource)root.FindNode("Shared");
 						ISource sharing = (ISource)root.FindNode("Sharing");
 
-						DataView viewBeforeLinking = sharing.DataView;
-						Assert.That(viewBeforeLinking?.Active, Is.True, "the source did not open, so this case proves nothing");
-
-						sharing.Surrogate = shared;
-						Assert.That(sharing.DataView, Is.Not.Null.And.SameAs(shared.DataView));
-
-						shared.Enabled = false;
-						DataView viewWhileSharedIsDisabled = sharing.DataView;
-						Assert.That(viewWhileSharedIsDisabled?.Active, Is.True, "the source did not open a view of its own, so the second half proves nothing");
-						sharing.UseBrowse = !sharing.UseBrowse;
-
-						Assert.Multiple(() =>
-						{
-							Assert.That(viewBeforeLinking.Active, Is.False, "the view the source had before it was linked was left open");
-							Assert.That(viewWhileSharedIsDisabled.Active, Is.False, "the view the source had while the shared one was disabled was left open");
-						});
+						beforeOpening?.Invoke(shared, sharing);
+						host.Open();
+						whileOpen(shared, sharing);
 					}
 					finally
 					{
@@ -133,5 +121,92 @@ namespace Alphora.Dataphor.UI.Tests
 				}
 			}
 		}
+
+		/// <remarks>
+		/// The second half disables the shared source while it is linked, which makes the linked source open a view of its
+		/// own.
+		/// </remarks>
+		[Test]
+		public void ASharingSourceClosesItsOwnView()
+		{
+			OnAForm
+			(
+				"expression=\"TableDee\"",
+				null,
+				(shared, sharing) =>
+				{
+					DataView viewBeforeLinking = sharing.DataView;
+					Assert.That(viewBeforeLinking?.Active, Is.True, "the source did not open, so this case proves nothing");
+
+					sharing.Surrogate = shared;
+					Assert.That(sharing.DataView, Is.Not.Null.And.SameAs(shared.DataView));
+
+					shared.Enabled = false;
+					DataView viewWhileSharedIsDisabled = sharing.DataView;
+					Assert.That(viewWhileSharedIsDisabled?.Active, Is.True, "the source did not open a view of its own, so the second half proves nothing");
+					sharing.UseBrowse = !sharing.UseBrowse;
+
+					Assert.Multiple(() =>
+					{
+						Assert.That(viewBeforeLinking.Active, Is.False, "the view the source had before it was linked was left open");
+						Assert.That(viewWhileSharedIsDisabled.Active, Is.False, "the view the source had while the shared one was disabled was left open");
+					});
+				}
+			);
+		}
+
+		/// <summary>
+		/// A shared source that is enabled but has nothing to show, because its query failed or it has none, leaves the
+		/// sharing source to its own query, whichever of opening and linking comes first; and it is shared once it does
+		/// have a view.
+		/// </summary>
+		[TestCase("expression=\"NoSuchTableInThisCatalog\"")]
+		[TestCase("")]
+		public void ASharingSourceOpensItsOwnViewWhileTheSharedOneHasNone(string sharedAttributes)
+		{
+			OnAForm
+			(
+				sharedAttributes,
+				(shared, sharing) => sharing.Surrogate = shared,
+				(shared, sharing) =>
+				{
+					Assert.That(shared.DataView, Is.Null, "the shared source opened a view, so this case proves nothing");
+					Assert.That(sharing.DataView?.Active, Is.True, "linked before the form opened");
+
+					sharing.Surrogate = null;
+					sharing.Surrogate = shared;
+					Assert.That(sharing.DataView?.Active, Is.True, "linked while the form was open");
+
+					shared.Expression = "TableDee";
+					Assert.That(sharing.DataView, Is.Not.Null.And.SameAs(shared.DataView), "after the shared source was given a query that works");
+					Assert.That(new[] { shared.Enabled, sharing.Enabled }, Is.All.True, "the author's Enabled setting was written");
+				}
+			);
+		}
+
+		/// <summary>
+		/// A shared source that has not opened yet is waited for: opening a query in the meantime would run it, and any
+		/// <c>BeginScript</c>, for nothing.
+		/// </summary>
+		[Test]
+		public void ASharingSourceWaitsForASharedOneThatHasNotOpenedYet()
+		{
+			List<DataView> views = new List<DataView>();
+			OnAForm
+			(
+				"expression=\"TableDee\"",
+				(shared, sharing) =>
+				{
+					sharing.Surrogate = shared;
+					sharing.OnUpdateView += (sender, args) => views.Add(sharing.DataView);
+				},
+				(shared, sharing) =>
+				{
+					Assert.That(shared.DataView?.Active, Is.True, "the shared source did not open, so this case proves nothing");
+					List<string> shown = views.ConvertAll(view => view == null ? "nothing" : ReferenceEquals(view, shared.DataView) ? "shared" : "its own");
+					Assert.That(shown, Is.EqualTo(new[] { "nothing", "shared" }));
+				}
+			);
+		}
 	}
 }
```
