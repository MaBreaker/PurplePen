@echo off

mkdir publish

dotnet run --file "..\Installer\GetVersion.cs" -- batch "..\AvPurplePen\bin\Release\net10.0-windows\PurplePenCore.dll" > "publish\setversion_VS.cmd"
call "publish\setversion_VS.cmd"

set "VERSION_STRING=3.5.5.%VERSION_REV%"
set "SETUP_BASENAME=purplepen-355%SETUP_BASENAME:~13%_VS"

"C:\Program Files (x86)\Inno Setup 6\iscc" "PurplePen_355.iss" /DVisualStudio=1 /DBuildDir="..\PurplePen\bin\Release\net10.0-windows" /DBeta=%VERSION_PRERELEASE% /DMyAppVersion=%VERSION_STRING% /DMyOutputBase=%SETUP_BASENAME%