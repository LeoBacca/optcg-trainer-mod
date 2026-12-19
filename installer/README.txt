OPTCG Trainer for OPTCGSim — beta
==================================

INSTALL
1. Close OPTCGSim.
2. Double-click "Install OPTCG Trainer.cmd".
   (If Windows asks "Do you want to run this file?" or SmartScreen appears, click "More info" -> "Run anyway".)
3. It finds your OPTCGSim by itself and installs/updates automatically (if you have more than one, pick the one you play with).
4. Open OPTCGSim just like before (or "OPTCGSim + Trainer" from your desktop or Start menu).
5. In the main menu press the blue OPTCG TRAINER button: your browser opens
   OPTCG Trainer, check the code is the same you see in the sim and press Link.
   You do it once.
   The account needs Pro access: without it the mod pauses and OPTCGSim works as if the mod wasn't
   there. Your notes, games and coach data stay safe and come back when the account is Pro again.
   The games you play while it's paused aren't uploaded and don't count in the Event Coach.

IN A GAME
- Add note: write what you're thinking ("maybe I shouldn't have played X").
  You'll find it in the replay, at that exact moment.
- Focus mode: only the board, Back to Main and Concede, in full screen. Esc to exit.
- Camera icon (bottom right): saves a picture to share, with the board, both trashes,
  your deck bottom and the cards you know in your opponent's hand.
  It goes to Pictures > OPTCG Trainer.
- At the end of the game the replay is already on your account:
  "Open this game in OPTCG Trainer" opens it.

WHAT IT CHANGES
- In your OPTCGSim folder it adds two small files: winhttp.dll and doorstop_config.ini (they load the mod
  when OPTCGSim starts). Nothing else is touched. If after an OPTCGSim update the OPTCG TRAINER button is
  missing, close OPTCGSim and open it from the "OPTCGSim + Trainer" shortcut.
- Everything else is in %LOCALAPPDATA%\OPTCGTrainer.
- It doesn't change the rules, the cards or the network of the game.
- It talks to optcgtrainer.com, and only after you link your account.
- When the game starts it asks GitHub if there's a newer OPTCG Trainer. If there is, it installs it by itself
  and you have it the next time you open OPTCGSim.

UNINSTALL
Double-click "Uninstall OPTCG Trainer".

PROBLEMS?
Step-by-step guide with pictures: https://optcgtrainer.com/mod
Tell Leo, and send the file %LOCALAPPDATA%\OPTCGTrainer\BepInEx\LogOutput.log
