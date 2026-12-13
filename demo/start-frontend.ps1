# TradeCore demo: start the Vite dev server (proxies /api to http://localhost:5080).
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

Set-Location (Join-Path $repo 'frontend')
Write-Host 'Starting TradeCore web app on http://localhost:5173'
npm run dev -- --host localhost --port 5173 --strictPort
