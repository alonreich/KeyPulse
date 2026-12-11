@echo off
setlocal
set "TOOL=ai-sanitize.exe"
set "EXE="
for %%P in ("%~dp0..\Compiled" "%~dp0..\..\Sanitization\Compiled") do if not defined EXE if exist "%%~P\%TOOL%" set "EXE=%%~fP\%TOOL%"
if not defined EXE for /d %%D in ("%~d0\*") do if not defined EXE if exist "%%~D\Sanitization\Compiled\%TOOL%" set "EXE=%%~D\Sanitization\Compiled\%TOOL%"
if not defined EXE (
  echo [ERROR] %TOOL% not found. Run dev_build.cmd once in the Sanitization project.
  set "RESULT=3"
  goto :done
)
pushd "%~dp0.." || exit /b 1
"%EXE%" check .
set "RESULT=%ERRORLEVEL%"
popd
:done
echo %CMDCMDLINE% | "%SystemRoot%\System32\find.exe" /i "%~nx0" >nul && pause
exit /b %RESULT%
