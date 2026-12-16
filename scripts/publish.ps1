# PERF-05: публикация FiFM — single-file и проверка trimming.
#
# Базовый сценарий: самодостаточная публикация в один файл (требование релиза —
# один исполняемый файл) в каталог release/<rid>.
# С ключом -Trimmed добавляется IL-тримминг в режиме partial: триммируются
# только помеченные IsTrimmable сборки (Avalonia 12), код FiFM не тримится —
# это безопасный режим для reflection-сценариев (плагины, JSON-конфигурация).
#
# Решение по AOT (зафиксировано в docs/PLAN-18-27.md): полный AOT не включается —
# загрузка плагинов через AssemblyLoadContext и reflection-сериализация
# System.Text.Json несовместимы с AOT; проверка ограничена trimming-публикацией.
#
# После публикации выполняется дымовой тест: FiFM.exe --version должен
# завершиться с кодом 0 и вывести строку «FiFM <версия>» (CLI обрабатывается
# до инициализации Avalonia, поэтому тест работает без дисплея).
param(
    [string]$Configuration = "Release",
    [string]$Rid = "win-x64",
    [switch]$Trimmed
)

$ErrorActionPreference = "Stop"

# Каталог артефактов публикации
if ($Trimmed) {
    $outDir = Join-Path "release" ($Rid + "-trimmed")
    $modeName = "trimmed (TrimMode=partial)"
} else {
    $outDir = Join-Path "release" $Rid
    $modeName = "single-file"
}

Write-Host "PERF-05: публикация $modeName -> $outDir"

# Чистый каталог: старые артефакты не должны смешиваться с новыми
if (Test-Path $outDir) {
    Remove-Item $outDir -Recurse -Force
}

$publishArgs = @(
    "publish", "src/FiFM.App",
    "--configuration", $Configuration,
    "--runtime", $Rid,
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    # Нативные библиотеки (SkiaSharp, HarfBuzz) внутри exe — иначе на диске
    # остаются отдельные .dll и «один файл» не получается
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    # LZMA-сжатие bundled-ассетов: размер exe падает примерно вдвое
    "-p:EnableCompressionInSingleFile=true",
    "--output", $outDir
)
if ($Trimmed) {
    $publishArgs += "-p:PublishTrimmed=true"
    $publishArgs += "-p:TrimMode=partial"
}

dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    Write-Error "Публикация завершилась с ошибкой (код $LASTEXITCODE)."
    exit $LASTEXITCODE
}

# Релиз — ровно один исполняемый файл: нативные .dll и отладочные .pdb
# в каталоге публикации не нужны (pdb дёргаются только при отладке)
Get-ChildItem $outDir -Include *.pdb,*.dll -Recurse |
    Where-Object { $_.Name -ne 'FiFM.exe' } |
    Remove-Item -Force

# Дымовой тест: --version отрабатывает до инициализации Avalonia.
# GUI-приложение (WinExe) не перехватывается через «&» — используем
# Start-Process с перенаправлением stdout и ожиданием завершения.
$exe = Join-Path $outDir "FiFM.exe"
if (-not (Test-Path $exe)) {
    Write-Error "Ожидаемый исполняемый файл не найден: $exe"
    exit 1
}

$stdoutFile = Join-Path ([System.IO.Path]::GetTempPath()) ("fifm-smoke-" + [guid]::NewGuid().ToString("N") + ".txt")
$proc = Start-Process -FilePath $exe -ArgumentList "--version" -NoNewWindow -Wait -PassThru -RedirectStandardOutput $stdoutFile
$versionOutput = (Get-Content $stdoutFile -Raw)
Remove-Item $stdoutFile -Force -ErrorAction SilentlyContinue

$smokeOk = ($proc.ExitCode -eq 0) -and ($versionOutput -match "^FiFM ")
if (-not $smokeOk) {
    Write-Error "Дымовой тест --version провален: код $($proc.ExitCode), вывод '$versionOutput'."
    exit 1
}

Write-Host "PERF-05: дымовой тест пройден — $versionOutput"
Write-Host "PERF-05: публикация $modeName успешна ($outDir)."