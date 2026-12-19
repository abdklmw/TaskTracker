$ErrorActionPreference = 'Stop'

Set-Location $PSScriptRoot

Write-Host "Pulling latest changes..." -ForegroundColor Cyan
git pull --ff-only
if ($LASTEXITCODE -ne 0) {
    throw "git pull failed with exit code $LASTEXITCODE"
}

Write-Host "Building and starting containers..." -ForegroundColor Cyan
docker compose up -d --build
if ($LASTEXITCODE -ne 0) {
    throw "docker compose up failed with exit code $LASTEXITCODE"
}

Write-Host "Current container status:" -ForegroundColor Green
docker compose ps
