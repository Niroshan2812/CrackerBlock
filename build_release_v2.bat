@echo off
title Building CrackerBlock v2.0 Release Package
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build_release_v2.ps1"
pause
