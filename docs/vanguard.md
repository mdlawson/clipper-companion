# The Vanguard Pro 96

What is different from the Clipper Pro Mini 60, for the Corsair Vanguard Pro 96 (USB 1b1c:2b0e) with firmware 2.8.171.

**Nobody has tried this app on a real one.** Everything here was found by running its firmware in an emulator, or in Corsair's Web Hub (V 1.2.42) where it
says "Web Hub". The emulator replaces the storage chip, USB, key scanning, the screen and all timing. So a fault that only a real keyboard has would not
have been seen. What isn't named here works as in [formats.md](formats.md), [firmware.md](firmware.md) and [saving.md](saving.md).

`VanguardPro96.cs` has these facts as code, and `VanguardOnFirmwareTests` checks them with the app's own saves.

## What was checked

With the app's own reading and saving, each time also after a restart:

- A factory keyboard is understood completely, and a complete backup has no problems.
- Colours (five layers), every animated effect in every direction, other keys, keys turned off, actions with Fn, tap and hold, Tap Lock, FlashTap, several actions on one key,
  macros, text, press distances and Rapid Trigger are stored. The keys were "pressed" in the emulator and sent what they should.
- The longest name (33 bytes), text (200 letters) and repeating macro (16 blocks), and another key on every key that can have one.
- Brightness, Win lock and Game Mode are stored and read back.
- Profiles are created up to five, chosen, moved and deleted.
- The power was cut at each of the 132 steps of a save, halfway through the step. The keyboard started each time, and nothing but this profile was touched. Until
  step 108 the old profile was complete, and from step 112 the new one. At steps 109 to 111 the profile itself was lost. In every case the app put the old one back from its backup.
- 25 saves in a row use no more storage than one.

## What is not known

- Anything about a real keyboard: how it feels, whether it freezes, how long a save takes, and whether a frozen one can be brought back.
- Whether brightness stays after unplugging. In the emulator it goes back to 100 %.
- What most of its keys do with Fn, and the setting behind Fn+F12 (property 277).
- The UK layout: the emulator has the US one. The places of the keys come from Web Hub.
- Whether Web Hub accepts what the app saved.

## Talking to it

- Messages are 1024 bytes long in both directions. A read gives 1019 bytes, the first write takes 1015 and the next ones 1019.
- It answers questions without a session, and opens a file while another one is open. The app uses neither.
- A setting that can't be changed gives status 5, not 4. Brightness that is too high gives status 1, not 15. Deleting a file that isn't there gives status 6.
- An unfinished write keeps only what arrived. So the profile's own file must fit into one message, and it does.
- Property 3 may only be 1 or 2, as on the Clipper. Other values restart it or start something else.

## Storage

- 32 MiB, in blocks of 4096 bytes. A file takes its length divided by 4096, rounded down, and one more. Files longer than 4096 bytes work, but the app writes none.
- When the power goes while it writes its table of files, it writes the next table over the unfinished one. What it read afterwards was right.
- Erased storage reads as `ff`, so a lost profile names the file 65535. No file has this number, and the app ignores it.

## Files

- A profile has two more references. At position 18 is a file for the dial (`16 00`), and the fourth reference after the name is a file for the screen (`37 00 01 01`), which names one more
  (`38 00`). The app checks their first bytes and keeps them as they are, also in a copy of a profile.
- Keys have codes up to 138. Distances exist for 103 key codes. The keys at the left (130 to 135) only switch: no press distance, Rapid Trigger or FlashTap.
- The action of the Game Mode key (130) and of Fn can't be changed in the app.
- It comes with the Fn bit off in the switches of keys that do nothing with Fn. The app turns it on when such a key gets an action with Fn.
- Up to 26 lighting layers ran without damage, and 27 wrote over other memory. The app still makes at most five.

## Settings

- The same as for the Clipper, apart from the indicator lights. Only the one for Win lock (99) can be switched. 155 and 156 can only be read, and 278 doesn't exist.

## With Fn

Known: P Pause, F1 Scroll Lock, F3 and F4 brightness, Num 1 End, Num 3 Page Down, Num 7 Home, Num 9 Page Up, Num 0 Insert, Win turns Win lock on or off, R Shift turns FlashTap on or off,
and the Stream Deck key opens Copilot. Other keys with a function of their own are shown as "Built in", and the app doesn't change them.

## Limits of the app

- Switching for programs is off on a real one, until somebody has tried the app on it. Choosing a profile by hand works.
- It can't be made a game controller in the app. Whether its firmware has that wasn't worked out, and neither was its reset with Esc.
- Corsair's `.cprofile` files can't be opened or saved for it.
- The guided test only accepts a Clipper.
