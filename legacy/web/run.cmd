@echo off
rem Runs Wire Mess from source (no build needed). Closing the app window stops it.
cd /d "%~dp0"
python src\app.py %*
