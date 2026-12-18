description: The pictures in the user's guide were taken from a much older version of the product, so a reader following the instructions sees windows on screen that do not match the ones printed beside the words.
architecture: docs/modernization-plan.md#ws8-documentation
files: docs/users-guide/dataphor-service.md, docs/images/dataphor-service-configuration-utility-main-form.png, docs/images/dataphor-service-configuration-utility-configuration-edit.png, src/windows/ConfigurationUtility/MainForm.cs, src/windows/Frontend.Client.Windows/Forms/EditInstanceForm.Designer.cs
repro: verified
severity: wrong-result
likelihood: normal-use
tradeoffs: Retaking a screenshot is manual work nobody can automate or check, the words beside each picture are still right, and a maintainer may reasonably say that readers of a twenty-year-old guide have long since learned to read past its pictures.
----
# The guides' pictures are of a product generation that no longer exists

## What is wrong

The two pictures the user's guide shows of the Service Configuration Utility are screen captures of a version of that utility from before this product had instances at all. Both were checked on 2026-12-18 against the forms as they are built today.

**`docs/images/dataphor-service-configuration-utility-main-form.png`** shows a window titled *Dataphor Status* holding an Options menu, a *Service Status* box, a Start button, an *Auto Start* check box and a *Configure...* button, and nothing else. The form built today (`src/windows/ConfigurationUtility/MainForm.cs`) also carries an *Instance* label and an instance picker, a *New...* button and an *Install...* button, and its check box reads *Auto Start Service*. A reader is being shown a window with no way to choose which instance they are configuring, beside instructions that assume they have chosen one.

**`docs/images/dataphor-service-configuration-utility-configuration-edit.png`** shows a dialog titled *Dataphor Server Configuration* with *Port #*, *Catalog Directory*, *Catalog Store Database Name*, *Password*, *Library Directory*, *Tracing Enabled*, *Log Errors* and OK and Cancel buttons. The dialog it stands for is `EditInstanceForm`, which has none of those four middle fields, answers through accept and reject buttons in a toolbar rather than OK and Cancel at the bottom, and is laid out as six titled boxes rather than one column. It was already wrong in every particular; `security-transport-instance-editor` then added a *Transport Security* box to the real dialog and a paragraph to the guide describing it, which the picture beside that paragraph does not show.

This is not the conversion damage `bug-the-guides-still-carry-damage-from-their-conversion` is about - the two images are intact, correctly linked and correctly captioned. They are simply pictures of a different, older program, and nobody has retaken them since.

## What the work is

Audit the guides' pictures against the product as it is built, and retake the ones that are wrong. There are 87 distinct image files referenced from `docs/`, of which the two above are confirmed wrong and the rest are unexamined - so the first piece of work is the audit, and the second is however much retaking it turns out to justify. Both pieces want a decision recorded for pictures that are *dated but not misleading*, since retaking all 87 is almost certainly not worth it.

What a reader needs from a picture here is to recognise the window in front of them and find the control the surrounding sentence names. A picture that no longer lets them do that is the bar for retaking.

## What makes it awkward

A screenshot cannot be checked by a tool, so nothing stops the next one going stale the same way; a picture retaken today is wrong again the first time the form beside it gains a field. Whoever does this should say in the ticket they close what they decided about that - whether the guides should carry fewer pictures and more words about what to look for, or whether a picture per form is worth re-taking each time the form changes.

The capture itself is ordinary: the utility is `artifacts/layout/debug/bin/DAEConfigUtil.exe`, and `DATAPHOR_INSTANCE_DIRECTORY` should be pointed at a scratch folder first or it reads and writes the computer's own instance list. Nothing in a capture may carry a real deployment's names or paths.
