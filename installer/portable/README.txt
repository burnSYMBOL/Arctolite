Arctolite (portable)
====================

Run Arctolite.exe. Nothing to install, no administrator rights needed.

- Everything stays in this folder: settings, Home layout and every app's data (notes, mail,
  calendars, browser data, AI chats...) go into the ArctoliteLaunchData folder next to the exe.
- It never installs itself and never changes Windows: no start at sign-in, no Start menu or desktop
  shortcuts, no taskbar pin, no default apps or Open with entries.
- Copy the whole folder to a USB drive and run it on any Windows 10/11 PC (x64 zip for most PCs,
  ARM64 zip for ARM PCs such as Snapdragon).
- portable.txt is what makes it portable. Keep it next to Arctolite.exe (or rename the exe to
  Arctolite-Portable.exe, which works on its own too).
- To move to a normal install, delete portable.txt and open Arctolite.exe; it offers to install for you.
  (Your portable settings stay in ArctoliteLaunchData; the installed copy starts fresh.)
- To remove it, delete this folder. Arctolite may leave a few temporary files in %TEMP% and,
  for reminders and alarms, Windows' notification registration under HKCU.

Updates: download the newer portable zip and replace Arctolite.exe (keep ArctoliteLaunchData and portable.txt).
