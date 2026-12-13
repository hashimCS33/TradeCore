# TradeCore demo: drop ONLY the isolated demo database so the next backend start re-creates it.
# Stop the backend first. The database name is fixed here on purpose; no other DB can be targeted.

$ErrorActionPreference = 'Stop'
$DemoDb = 'TradeCore_Demo'
if ($DemoDb -ne 'TradeCore_Demo') { throw 'Refusing: this script only drops TradeCore_Demo.' }

$sql = "IF DB_ID(N'$DemoDb') IS NOT NULL BEGIN ALTER DATABASE [$DemoDb] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [$DemoDb]; PRINT 'Dropped $DemoDb'; END ELSE PRINT '$DemoDb does not exist';"
sqlcmd -S '(localdb)\MSSQLLocalDB' -E -d master -b -Q $sql
if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed with exit code $LASTEXITCODE" }

Write-Host 'Next: run demo\start-backend.ps1 (re-creates base data), then: node demo\seed-demo-data.mjs'
