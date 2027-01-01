# What keys do with Fn

On the Clipper Pro Mini 60. [vanguard.md](vanguard.md) has what is known about the Vanguard Pro 96.

Source: the table in Corsair's web app and the online manual. Names are for the UK layout. What the keys send, Fn+Q, Fn+R, and which keys do nothing
were also checked on the firmware in an emulator (`FnLayerOnFirmwareTests`). On the real keyboard, a key with its own action with Fn sent that and kept its normal one without Fn. The other functions were not tried. `ClipperProMini60.cs` has the same table: change
both together.
The function of a key goes away when the key gets its own action with Fn.

| Key | Code | With Fn |
|---|---|---|
| Esc | 41 | ` (~ with Shift) |
| 1 to 0 | 30 to 39 | F1 to F10 |
| - | 45 | F11 |
| = | 46 | F12 |
| Backspace | 42 | Delete |
| Tab | 43 | Rapid Trigger on or off |
| Q, W, E, R, T | 20, 26, 8, 21, 23 | Profile 1 to 5 |
| I | 12 | Insert |
| O | 18 | Scroll Lock |
| P | 19 | Print Screen |
| [ | 47 | Home |
| ] | 48 | End |
| # (UK), \ (US) | 50, 49 | Page Up |
| Enter | 40 | Page Down |
| Caps | 57 | FlashTap on or off |
| G | 10 | Game Mode on or off |
| H, J | 11, 13 | Press distance 0.1 mm down or up. Rapid Trigger's distance while that is on |
| L | 15 | Play or pause |
| ; | 51 | Previous track |
| ' | 52 | Next track |
| Z | 29 | Record a macro on the keyboard |
| N, M | 17, 16 | Brightness 20% down or up |
| , | 54 | Mute |
| . | 55 | Volume down |
| / | 56 | Volume up |
| R Shift, R Alt, Menu, R Ctrl | 110, 111, 101, 109 | Up, left, down, right |
| Win | 108 | Win lock. PlayStation mode when held for 5 seconds |
| L Alt | 107 | Calibration of the keys. Less certain. **Don't try it: no undo is known** |

These do nothing with Fn: A, S, D, F, B, C, V, Y, U, K, X, Space, L Shift, L Ctrl and the key left of Z (4, 22, 7, 9, 5, 6, 25, 28, 24, 14, 27, 44,
106, 105, 100).

## Rules

- Keys 10, 29, 107, 108 and 122 (G, Z, L Alt, Win and Fn) never get a new action with Fn, not even "Nothing". Profiles that already have one keep it, and the app
  doesn't change it. A file that would add one is refused as a whole, with the reason. A file without it gives the function back.
- An action with Fn is an entry with flags 1, and a cleared Fn bit in the byte of that key's switches. Without the entry the key does nothing with Fn.
  To give back the function, remove the entry and set the bit.
- Profiles 2 to 5 come with the Fn bit cleared on the 15 keys that do nothing and on L Alt. These don't count as switched off,
  except that the app shows L Alt's function as off. Reset puts the bit back to what the profile came with: off for these keys when the bit of the Fn key
  itself is off, else on (our rule, it fits all five delivered profiles). A key's bit for Fn never changes when only its own action does.
