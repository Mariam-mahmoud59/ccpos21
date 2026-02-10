---
description: Build Windows installer and clean old installers
---

# Build Installer Workflow

This workflow builds the application in Release mode, then creates a Windows installer using Inno Setup, and cleans up previous installer files.

// turbo-all

## Prerequisites
- Inno Setup 6 must be installed

---

## Steps

1. Clean old installers from the output directory:
```powershell
Remove-Item -Path "D:\pos cc\publish\installer\*.exe" -Force -ErrorAction SilentlyContinue
```

2. Build the application in Release mode (x64):
```powershell
cd "D:\pos cc\src\POSSystem"
dotnet publish -c Release -r win-x64 --self-contained true -o "D:\pos cc\publish\app-x64"
```

3. Build the installer using Inno Setup:
```powershell
& "C:\Users\anony\AppData\Local\Programs\Inno Setup 6\ISCC.exe" "D:\pos cc\publish\POSSystem_Setup.iss"
```

4. Show the created installer file:
```powershell
Get-ChildItem "D:\pos cc\publish\installer\*.exe" | Select-Object Name, Length, LastWriteTime
```
