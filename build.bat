@echo off
setlocal
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo .NET Framework C# compiler could not be found. 1>&2
    exit /b 1
)
"%compiler%" /nologo /platform:x86 /target:winexe ^
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ^
    /out:"%~dp0War3FriendlyOverlay.exe" "%~dp0War3FriendlyOverlay.cs"
exit /b %errorlevel%
