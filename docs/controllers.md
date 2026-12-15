# Controllers

SaveVault can be used with a controller, for the Steam Deck in Game Mode and for a couch PC.

## Buttons

| Button            | Does                                                                     |
| ----------------- | ------------------------------------------------------------------------ |
| D-pad, left stick | move the focus (held: repeats after 0.4 s, like a held arrow key)        |
| A                 | press the focused button or open the focused item (Enter)                |
| B                 | close a dialog, cancel (Escape)                                          |
| X                 | back up the selected game                                                |
| Y                 | search games                                                             |
| LB / RB           | the page before or after on the rail (Library, Storage, Guard, Settings) |

The buttons act only while the SaveVault window is in front, never while a game is.

## Where the input comes from

`Gamepads.Open` (Infrastructure) picks the first that works:

1. **SDL2's game controller API**, from the SDL2 library already on the system: every Steam Deck and most Linux
   desktops have it (`libSDL2-2.0.so.0`), and on Windows an `SDL2.dll` next to the app is used if present. SaveVault does
   not ship SDL2. SDL2 knows hundreds of controllers and Steam Input's virtual one.
2. **XInput** on Windows (`xinput1_4.dll`, part of Windows 8 and later): Xbox controllers, and anything Steam Input
   presents as one.

With neither, the app works with keyboard and mouse as before. The state is polled 60 times a second
(`GamepadInput`), turned into actions (`GamepadMapper`, tested alone) and played as the keys they stand for, so lists,
XY focus and dialogs behave exactly as with a keyboard.

## The Deck layout

A window 1280 px wide or less, as on the Steam Deck's screen, switches to the Deck layout (DESIGN.md): narrower side
columns, the watcher pill folded away, and controls at least 48 px tall. `ScreenshotTests` renders it as
`library-deck-*.png`.
