description: On a high-resolution screen the desktop client and the development environment are scaled up by Windows rather than drawing themselves at the right size, so text and icons look soft; make them draw at the screen's real resolution instead.
architecture: docs/modernization-plan.md#ws6-windows-client-and-dataphoria
files: src/windows/WindowsClient/, src/windows/Frontend.Client.Windows/, src/windows/DAE.Client.Controls/, src/windows/Dataphoria/, src/windows/Dataphoria/Visual/
tradeoffs: Every pixel position in a hundred thousand lines of hand-laid-out forms is a place this can go wrong, the product's own forms are generated from the schema at run time so the result is not fully knowable from the source, and a maintainer may well decide that a slightly soft but correct user interface beats a sharp one with clipped labels.
----
## What this is

Windows tells an application what resolution the screen really is, and an application that does not ask gets scaled up by the system: everything is the right *size* but drawn at a lower resolution and stretched, which is why text and icons look blurry on a modern laptop screen. An application that does ask has to position and size everything itself at the real resolution.

The Windows client and the development environment do not ask. WS6 ported them deliberately keeping that behaviour — the plan's instruction is "start in the same DPI mode as today (unaware); improving it is separate work" — because changing it at the same time as changing framework would have made every layout difference impossible to attribute. This is that separate work.

## Why someone would want it

Both programs are what a user looks at all day, and on any recent laptop or 4K monitor they look noticeably worse than the applications beside them. It is the most visible remaining difference between this product and a current one, and it costs nothing at run time once it is right.

## What it would have to cover

- The desktop client and every control a form is built from: the data-bound control library, the Windows client's own forms and dialogs, and the elements the derivation engine generates forms out of.
- The development environment, including the schema designer's drawing surface, which computes coordinates rather than laying out controls, and the form designer, which shows a form being edited at the size it will really be.
- The third-party editor and docking components, whichever ones the product carries by then.
- Application forms, which are generated at run time from the schema and from form documents an application ships. Those documents carry explicit sizes and positions, so a form that a site has customised is part of the surface this touches and cannot be checked from this repository alone. That is the part that makes this hard rather than tedious, and it is the reason the decision to attempt it belongs to a human.

## What would say it worked

The two programs on a scaled display, side by side with the version before the change, at 100%, 150% and 200% scaling and across a monitor change while running: nothing clipped, nothing overlapping, no label cut off, no dialog larger than the screen. Any automated check is secondary — this is a thing a person has to look at.
