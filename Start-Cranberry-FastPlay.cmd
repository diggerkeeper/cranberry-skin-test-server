@echo off
rem Signs in with "Keep me signed in on this PC" and presses Play by itself.
rem Sign in once in the launcher with that box ticked; the launcher stays open (minimised) while you play.
setlocal
set "CRANBERRY_LOCAL_FAST_PLAY=1"
start "" "%~dp0Cranberry.Launcher.exe"
