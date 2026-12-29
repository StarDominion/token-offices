@echo off
rem Opens the office. Sets it up first, or rebuilds it, when needed.
rem   start.bat [path to Godot 4.8 .NET]
setlocal
cd /d "%~dp0"
where node >nul 2>nul
if errorlevel 1 (
  echo Node.js was not found. Install it from https://nodejs.org
  goto failed
)
node setup.mjs --if-needed "%~1"
if errorlevel 1 goto failed
node plugin\scripts\open.mjs
if errorlevel 1 goto failed
exit /b 0

:failed
pause
exit /b 1
