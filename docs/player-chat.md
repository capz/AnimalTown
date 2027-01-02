# Player chat

## Physical keyboard

Connect a GameCube keyboard to port 2, 3 or 4. In Dolphin, choose **GameCube
Keyboard** for the corresponding port and configure its keys. Keep the player
controller in port 1. A keyboard glyph appears beside the connection icon
while at least one keyboard is present.

Press **Enter** or start typing during free play to open a shared draft above
the lower-left margin. Menus and conversations keep focus. Attaching a
keyboard while holding a key requires releasing it before the first press.
White text replaces the clock without a backing bubble. The draft wraps upward and keeps its blinking caret.
**Backspace** erases one character, **Escape** discards the draft, and
**Enter** sends a nonempty message. Disconnecting the last keyboard clears the draft.
Printable ASCII uses US punctuation, Shift and Caps Lock. Held text and editing keys repeat after 450 ms at 50 ms intervals. Enter, Escape and shortcuts never repeat.
Use arrows, Home/End, Shift selection, Ctrl+Left/Right for words, Delete,
Ctrl+A/C/X/V and one level of Ctrl+Z/Y undo and redo. The clipboard is
game-local. Enter inserts a line break in letters and notices. Ctrl+Enter
requests submission. Name entry uses the existing permitted characters and auto-case.

## Quick chat and reactions

From R chat press Y. Choose with the stick or D-pad, left/right by six,
A to use, X for recent messages, Y for reactions and B to return.
F1 through F12 send presets during play or insert into a nonempty draft.
Shift with those keys shows a reaction. Type /wave, /laugh, /cry, /dance,
/heart, /cheer, /surprise, /blush, /clap, /nod, /sleep or /think, optionally
followed by a space and speech. The cue is a floating animated label.
Up/down recall your last 32 lines, Tab completes the current name prefix,
and Page Up opens recent messages. History is session-only and respects
online mutes.

The high bit in SessionState sequence advertises support for social cues.
Only then may clients set bit 7 of the movement batch flags, with bits 1..4
carrying 0 for idle, 1 for typing or 2..13 for reactions. Bit 0 stays run.
The server returns the cue in the upper slot nibble only to opted-in peers.
Presence expires after 1200 ms without fresh input. Draft text never travels
with movement.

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

Press Z three times to show debug menus. In local play, start a message with
one command. Only the first command runs. A second slash command cannot
supply arguments to the first, even if the first is invalid. With debug menus
hidden, slash text is ordinary speech.

| Command | Result |
| --- | --- |
| `/tod 18:47` | Preview a 24-hour time from 00:00 through 23:59. |
| `/season winter` | Preview spring, summer, fall or winter. |
| `/stats on`, `/stats off` | Show or hide the SDK performance overlay. These commands are its only controls. Returning to the title hides it. |
| `/cloudup` | Check the selected server's health. |
| `/netup` | Check Internet access with a TCP connection to github.com on port 443. |
| `/home` | Move to your own front door and enter. |
| `/givecash` | Add up to 1,000 acorns without exceeding the wallet limit. |
| `/heli`, `/shop`, `/koban` | Open travel, the shop counter or lost property. |

Time and season previews leave the saved calendar alone. You can also give
a resident a line of dialogue.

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

Hosted speech uses the existing online chat service.
