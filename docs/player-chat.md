# Player chat

## Physical keyboard

Connect a GameCube keyboard to port 2, 3 or 4. In Dolphin, choose **GameCube
Keyboard** for the corresponding port and configure its keys. Keep the player
controller in port 1. A keyboard glyph appears beside the connection icon
while at least one keyboard is present.

Press **Enter** or start typing during free play to open a shared draft above
the lower-left margin. Menus and conversations keep focus. Attaching a
keyboard while holding a key requires releasing it before the first press.
The draft replaces the clock, wraps upward and shows a blinking caret.
**Backspace** erases one character, **Escape** discards the draft, and
**Enter** sends a nonempty message. Disconnecting the last keyboard clears the draft.
Printable ASCII uses US punctuation, Shift and Caps Lock. Each press types once.

Both keyboards accept up to 120 characters per message in local and hosted
play. Local speech uses the same speaker, debug commands, pagination and
dialogue controls as controller chat.

## Controller keyboard

Press **R** while playing to open chat. The controller keyboard
accepts up to 120 printable ASCII characters using the game's existing IPL font.
The town and NPC journeys continue while the player types.

| Control | Action |
| --- | --- |
| Stick / D-pad | Select a key |
| A | Type the selected character |
| L | Switch lowercase / uppercase |
| R | Add a space |
| X | Erase the last character |
| START | Send |
| B | Cancel and return to the previous screen |

Ordinary speech uses the active playable villager's name and the regular
dialogue panel. Text wraps using actual IPL glyph advances, including unbroken
words; longer messages use three-line pages. A or B finishes the current page's
typewriter animation, then advances or closes it. Chat drafts and messages are
transient and do not enter the memory-card save.

## Letters and notice-board messages

Letter writing uses the same QWERTY keyboard, key styling, stick/D-pad navigation
and A/X/L/R controls as chat. Letters are limited to 200 Unicode scalars after normalization, both offline and
online. Notice-board drafts still allow 1,000 characters; chat is unchanged.
Existing saves containing longer letters are not supported by this limit. **R** inserts a space; the keyboard's **NL** key replaces chat's selectable
SP key and inserts a line break without taking over the global Z gesture.

Letters keep **Y** for choosing a present. **START** opens the existing send
confirmation, and **B** opens the draft-discard confirmation. Returning from
either confirmation, a present selection or a failed send retains the draft,
selected key and letter case. Sending or discarding releases the temporary
keyboard. Mail still goes through the letter service, so typing slash commands
in a letter never invokes chat commands.

## Debug commands

With debug menus visible (toggle with three consecutive Z presses), enter:

```text
/attend rowan Come over here!
```

Replace `rowan` with a resident's full lowercase name, as shown in the Jobs tab.
The resident's own name labels the supplied dialogue, and that resident gets
the shared attention icon for the duration of the conversation. Existing room,
viewport, horizon and depth culling still apply; the command neither moves the
NPC nor pins an off-screen model in RAM. The cue is released when the dialogue
ends or debug menus are hidden. Missing arguments, uppercase names and unknown
commands show an editable error in the keyboard panel.

The current debug-menu setting is checked when sending, including if it changed
while entering text. With debug menus hidden, slash-prefixed text is ordinary
player speech and has no command side effects.

This implements local speech and debug attention. The existing online transport
remains a separate feature; no remote delivery or automatic NPC replies are
claimed.
