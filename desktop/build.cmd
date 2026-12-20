@echo off
setlocal
set DESKTOP=%~dp0
set ROOT=%DESKTOP%..
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set CSC=%FW%\csc.exe

if not exist "%DESKTOP%bin" mkdir "%DESKTOP%bin"
if not exist "%DESKTOP%bin\runtimes\win-x64\native" mkdir "%DESKTOP%bin\runtimes\win-x64\native"

"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /utf8output /codepage:65001 ^
 /win32manifest:"%DESKTOP%src\app.manifest" ^
 /out:"%DESKTOP%bin\AI-UI-Tuner.exe" ^
 /r:"%FW%\System.dll" ^
 /r:"%FW%\System.Core.dll" ^
 /r:"%FW%\System.Drawing.dll" ^
 /r:"%FW%\System.Windows.Forms.dll" ^
 /r:"%FW%\System.Web.Extensions.dll" ^
 /r:"%FW%\System.Xaml.dll" ^
 /r:"%FW%\WPF\WindowsBase.dll" ^
 /r:"%FW%\WPF\PresentationCore.dll" ^
 /r:"%FW%\WPF\PresentationFramework.dll" ^
 /r:"%FW%\WPF\UIAutomationClient.dll" ^
 /r:"%FW%\WPF\UIAutomationTypes.dll" ^
 /r:"%DESKTOP%lib\Microsoft.Web.WebView2.Core.dll" ^
 /r:"%DESKTOP%lib\Microsoft.Web.WebView2.Wpf.dll" ^
 "%DESKTOP%src\*.cs"

if errorlevel 1 (
  echo BUILD FAILED
  exit /b 1
)

copy /y "%DESKTOP%lib\Microsoft.Web.WebView2.Core.dll" "%DESKTOP%bin\" >nul
copy /y "%DESKTOP%lib\Microsoft.Web.WebView2.Wpf.dll" "%DESKTOP%bin\" >nul
copy /y "%DESKTOP%lib\WebView2Loader.dll" "%DESKTOP%bin\" >nul
copy /y "%DESKTOP%lib\WebView2Loader.dll" "%DESKTOP%bin\runtimes\win-x64\native\" >nul
copy /y "%ROOT%\core\ai-ui-tuner.js" "%DESKTOP%bin\ai-ui-tuner.js" >nul
copy /y "%DESKTOP%assets\home.html" "%DESKTOP%bin\home.html" >nul
copy /y "%DESKTOP%assets\native-tuner.html" "%DESKTOP%bin\native-tuner.html" >nul
copy /y "%DESKTOP%assets\live-tuner.html" "%DESKTOP%bin\live-tuner.html" >nul
if not exist "%DESKTOP%bin\bridges" mkdir "%DESKTOP%bin\bridges"
xcopy /y /q /e "%ROOT%\bridges\*" "%DESKTOP%bin\bridges\" >nul

if not exist "%DESKTOP%bin\demo" mkdir "%DESKTOP%bin\demo"
xcopy /y /q /e "%ROOT%\demo\*" "%DESKTOP%bin\demo\" >nul

echo BUILD OK -^> %DESKTOP%bin\AI-UI-Tuner.exe

if defined AI_UI_TUNER_DEPLOY (
  if not exist "%AI_UI_TUNER_DEPLOY%" mkdir "%AI_UI_TUNER_DEPLOY%"
  xcopy /y /q /e "%DESKTOP%bin\*" "%AI_UI_TUNER_DEPLOY%\" >nul
  if errorlevel 1 (
    echo DEPLOY FAILED -^> %AI_UI_TUNER_DEPLOY%
    exit /b 1
  )
  echo DEPLOYED -^> %AI_UI_TUNER_DEPLOY%\AI-UI-Tuner.exe
)
