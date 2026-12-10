@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

rem 啟動 DrawBoard 電腦端：有 .NET SDK 就先建置（只會重新編譯有改過的部分），再執行。

set "PROJ=pc-host\PcHost\PcHost.csproj"
set "EXE=pc-host\PcHost\bin\Release\net8.0-windows\DrawBoardHost.exe"

tasklist /FI "IMAGENAME eq DrawBoardHost.exe" 2>nul | find /I "DrawBoardHost.exe" >nul
if not errorlevel 1 goto already_running

where dotnet >nul 2>nul
if errorlevel 1 goto no_dotnet

echo 正在建置電腦端程式...
dotnet build "%PROJ%" -c Release -nologo -v q
if errorlevel 1 goto build_failed
goto run

:no_dotnet
if exist "%EXE%" goto run
echo.
echo 找不到 .NET 8 SDK，也還沒有建置好的程式。
echo 請先安裝 .NET 8 SDK：https://dotnet.microsoft.com/download/dotnet/8.0
echo.
pause
exit /b 1

:build_failed
echo.
echo 建置失敗，請看上面的錯誤訊息。
echo.
pause
exit /b 1

:already_running
echo DrawBoard 電腦端已經在執行中，請看右下角系統匣。
timeout /t 3 >nul
exit /b 0

:run
start "" "%EXE%"
echo 已啟動 DrawBoard 電腦端，請看右下角系統匣。
timeout /t 2 >nul
exit /b 0
