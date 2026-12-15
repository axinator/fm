# PERF-06: прогон бенчмарков производительности в CI.
# Запускает тесты с категорией Perf (бюджетные проверки по PerfBudget)
# и сохраняет сводку в файл для артефактов сборки.
param(
    [string]$Configuration = "Release",
    [string]$OutputPath = "perf-summary.txt"
)

$ErrorActionPreference = "Stop"

Write-Host "PERF-06: запуск бенчмарков (категория Perf, конфигурация $Configuration)..."
$result = dotnet test tests/FiFM.Core.Tests `
    --configuration $Configuration `
    --filter "Category=Perf" `
    --nologo `
    --verbosity minimal

$exitCode = $LASTEXITCODE

$summary = @"
PERF-06 сводка бенчмарков
Дата: $(Get-Date -Format o)
Конфигурация: $Configuration
Код возврата: $exitCode

$result
"@

$summary | Out-File -FilePath $OutputPath -Encoding utf8
Write-Host "Сводка сохранена в $OutputPath"

if ($exitCode -ne 0) {
    Write-Error "Бенчмарки превысили бюджеты производительности (PerfBudget)."
    exit $exitCode
}

Write-Host "PERF-06: все бюджеты производительности соблюдены."
