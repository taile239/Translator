@echo off
rem Builds Translator.exe with the MSBuild that ships inside Windows (.NET Framework 4.x).
rem Output: bin\Release\Translator.exe   (pass /p:Configuration=Debug for a debug build)
setlocal
set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\MSBuild.exe"
"%MSBUILD%" "%~dp0Translator.csproj" /nologo /verbosity:minimal /p:Configuration=Release %*
