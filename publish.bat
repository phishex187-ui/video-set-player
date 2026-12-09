@echo off
setlocal enabledelayedexpansion

cd /d "%~dp0"

set "TAG=%~1"
if "%TAG%"=="" set /p "TAG=Введите тег (например v1.0.0): "
if "%TAG%"=="" exit /b 1
if /i not "%TAG:~0,1%"=="v" set "TAG=v%TAG%"

call build.bat || exit /b 1

where git >nul 2>nul || (
    echo Git не найден. Установите Git for Windows.
    exit /b 1
)

if not exist ".git" (
    git init -b main || exit /b 1
)

git remote get-url origin >nul 2>nul
if errorlevel 1 (
    set /p "REMOTE=Вставьте HTTPS-ссылку репозитория GitHub: "
    if "!REMOTE!"=="" exit /b 1
    git remote add origin "!REMOTE!" || exit /b 1
)

git add -A

git diff --cached --quiet
if errorlevel 1 (
    set "MSG=%~2"
    if "!MSG!"=="" set "MSG=Release %TAG%"
    git commit -m "!MSG!" || exit /b 1
)

git push -u origin main || exit /b 1

git rev-parse -q --verify "refs/tags/%TAG%" >nul 2>nul
if not errorlevel 1 (
    echo Тег %TAG% уже существует. Укажите следующий, например v1.0.1.
    exit /b 1
)

git tag "%TAG%" || exit /b 1
git push origin "%TAG%" || exit /b 1

echo Готово. GitHub Actions соберёт релиз %TAG%.
