@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo 小柯後台框架（獨立執行）。關閉這個視窗或按 Ctrl+C 即停止。
MarkKe.Admin.exe
pause
