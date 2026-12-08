description: The connect dialog can be dragged smaller than its author ever allowed when the display is scaled above 100 %, because the floor it sets on its own size is reinterpreted as the dialog grows for the display.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/Frontend.Client.Windows/Forms/ServerConnectForm.cs, tests/UI.Tests/ScalingBaselineTest.cs
repro: static
severity: edge-case
likelihood: unusual
tradeoffs: Nobody has reported it, and it only bites a user who drags the connect dialog all the way down to its floor on a scaled display, where the result is a dialog about 32 design dots shorter than its author allowed rather than anything unusable - a maintainer could reasonably decline moving a statement out of a designer-generated region for that.
----
# A minimum window size written as a design dot count comes out too small

## What is wrong

`ServerConnectForm` is one of the client's own dialogs laid out in absolute coordinates, so it carries the 96-by-96 scaling baseline and lets the one `AutoScaleMode.Dpi` pass grow its layout for the display. Among the sizes its designer region states is a floor on how small a user may drag it: `this.MinimumSize = new System.Drawing.Size(250, 228);`, written - like every other fixed number in that file - for a 96 dots-per-inch display.

That floor is a *window* size, with the window's border and caption bar inside it, and the scale pass does not simply double it. Windows Forms subtracts the chrome **as it is on the display the form is on**, scales what is left, and adds the same chrome back. The number was written against 96-dot chrome, so the chrome it is scaled against is the wrong one and the floor comes out too low.

Measured 2026-12-08 on a 192 dots-per-inch display, with a bare form carrying the same 96-by-96 baseline and making the same two statements the dialog makes (`ClientSize` 398 by 330, then `MinimumSize` 250 by 228):

| | `MinimumSize` after the scale pass | intended |
|---|---|---|
| 96 dots per inch | 250 by 228 - unchanged, the identity | 250 by 228 |
| 192 dots per inch | **474 by 385** | 494 by 449 |

474 is `(250 - 26) * 2 + 26` and 385 is `(228 - 71) * 2 + 71`, the chrome at 192 being 26 by 71; the intended numbers are the same arithmetic done against the 16-by-39 chrome the constants were written for. So on a display at 200 % the dialog can be dragged 20 dots narrower and 64 dots shorter than its author allowed - 32 design dots of height, which is the floor's whole margin of safety against its own contents.

Nothing moves at 96 dots per inch, and nothing is clipped at the size the dialog *opens* at: `ClientSize` 398 by 330 is far above the floor either way. Only a user who resizes the dialog downwards meets this.

## What a fix has to satisfy

- At 96 dots per inch the floor must stay exactly 250 by 228, as every change in this area must.
- Above 96 the floor must be the same *physical* size the 96-dot one describes - the scaled client minimum plus whatever chrome the display actually has.
- **A different constant cannot do it.** The value that would come out right is the intended client minimum plus the chrome at the *display's* resolution, and that is not a constant: measured, 260 by 260 is the value that yields the intended floor at 192 and it is wrong at 96. So the floor has to be stated somewhere the display's own chrome is known, which is after the scale pass rather than inside the designer region - and `MinimumSize` has no client-area counterpart to assign the way `ClientSize` is assigned, so whatever is done here is a new shape for this code base rather than an application of an existing one.
- Whatever shape it takes, `docs/architecture/high-resolution.md` owns the rule and gains it, beside the `ClientSize`-rather-than-`Size` rule it already carries.

## Second arm: the guard does not cover this spelling

`ScalingBaselineTest` in `tests/UI.Tests` holds the sibling rule - a form carrying the baseline states how big it is with `ClientSize`, never with `Size` - as a source-text invariant over every file in the baseline list. Its regex matches the one spelling, so `MinimumSize` and `MaximumSize` go straight past it, which is why this site was never reported. The fixture's own remarks record that, and name this ticket.

Widening the regex to `MinimumSize` and `MaximumSize` closes the class rather than this instance, and should be done **with** the fix rather than before it: `ServerConnectForm` is the only occurrence of either spelling in a baseline-carrying file today, so the widened guard needs no exception list - and adding one for a site known to be wrong would be exactly the wrong record to leave.

Deliberately out of scope for the widening: `Width`, `Height`, `Bounds` and `SetBounds` also reach a window's outer size, and the two instances of those in baseline-carrying files are both correct - `ExceptionForm` computes a `Bounds` from live font metrics, which already carry the display's resolution, and `Dataphoria` restores a `Bounds` saved in device coordinates. A guard over those spellings would report two correct sites, which is not worth an exception list.
