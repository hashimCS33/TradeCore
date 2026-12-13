# TradeCore demo: start the API against the isolated demo database (TradeCore_Demo).
# On first start the API migrates the empty DB and seeds the base demo tenant (Development only).
# appsettings.json is NOT changed; the connection string is overridden for this process only.

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = 'Server=(localdb)\MSSQLLocalDB;Database=TradeCore_Demo;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True'

Write-Host 'Starting TradeCore API on http://localhost:5080 (database: TradeCore_Demo)'
dotnet run --project (Join-Path $repo 'backend\src\CodeVerseTrade.Api') --launch-profile CodeVerseTrade.Api
