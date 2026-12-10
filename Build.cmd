@echo off
setlocal
set "ACW_FRAMEWORK=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%ACW_FRAMEWORK%\csc.exe" set "ACW_FRAMEWORK=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "ACW_OUT=%~1"
if not defined ACW_OUT set "ACW_OUT=%~dp0."
if not exist "%ACW_OUT%\" mkdir "%ACW_OUT%" || exit /b 1
"%ACW_FRAMEWORK%\csc.exe" /nologo /target:winexe /platform:anycpu /langversion:5 /codepage:65001 /optimize+ /warnaserror+ ^
  "/out:%ACW_OUT%\ActionCenterWheel.exe" "/win32manifest:%~dp0ActionCenterWheel.manifest" ^
  "/reference:%ACW_FRAMEWORK%\System.Windows.Forms.dll" "/reference:%ACW_FRAMEWORK%\System.Drawing.dll" ^
  "/reference:%ACW_FRAMEWORK%\WPF\WindowsBase.dll" "/reference:%ACW_FRAMEWORK%\WPF\UIAutomationClient.dll" ^
  "/reference:%ACW_FRAMEWORK%\WPF\UIAutomationTypes.dll" "/reference:%ACW_FRAMEWORK%\System.Web.Extensions.dll" "/reference:%ACW_FRAMEWORK%\Accessibility.dll" ^
  "%~dp0Program.cs" "%~dp0ShellWorker.cs" "%~dp0GesturePolicy.cs" "%~dp0TaskbarWheel.cs" ^
  "%~dp0PanelBlankArea.cs" "%~dp0BorrowedBlank.cs" "%~dp0ColdLayoutProbe.cs" "%~dp0ColdLayoutGeometry.cs" ^
  "%~dp0ServiceControl.cs" "%~dp0ManagerForm.cs"
exit /b %ERRORLEVEL%
