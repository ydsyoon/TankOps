#requires -Version 7
<#
.SYNOPSIS
  deploy/.env 를 무작위 비밀값으로 생성한다. 이미 있으면 덮어쓰지 않는다(-Force 로 재생성).
.DESCRIPTION
  저장소에는 어떤 비밀값 기본값도 두지 않는다(설계서 §8.3). 생성된 .env 는 .gitignore 대상.
#>
param([switch]$Force)

$ErrorActionPreference = 'Stop'
$envFile = Join-Path $PSScriptRoot '..' 'deploy' '.env'

if ((Test-Path $envFile) -and -not $Force) {
    Write-Host "이미 존재합니다: $envFile (재생성하려면 -Force)"
    exit 0
}

function New-Secret([int]$Length = 24) {
    # SQL Server 복잡도 규칙(대·소문자·숫자·기호)을 항상 만족하도록 각 문자군을 하나 이상 포함
    $sets = @('ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnopqrstuvwxyz', '23456789', '!#%*+-=?@_')
    $all = -join $sets
    $chars = foreach ($s in $sets) { $s[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($s.Length)] }
    $chars += 1..($Length - $sets.Count) | ForEach-Object { $all[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($all.Length)] }
    -join ($chars | Sort-Object { [System.Security.Cryptography.RandomNumberGenerator]::GetInt32([int]::MaxValue) })
}

@"
# 생성: $(Get-Date -Format 'yyyy-MM-dd HH:mm') — 커밋 금지
SQL_SA_PASSWORD=$(New-Secret 28)
SEED_USER_PASSWORD=$(New-Secret 16)
SEED_ENABLED=true
# ERP 연계(가상 ERP 와 TankOps 가 서로 검증): 수신 API 키·서명 키, 송신 서명 키
ERP_API_KEY=$(New-Secret 32)
ERP_INBOUND_HMAC=$(New-Secret 40)
ERP_OUTBOUND_HMAC=$(New-Secret 40)
"@ | Set-Content -Path $envFile -Encoding utf8NoBOM

Write-Host "생성했습니다: $envFile"
Write-Host "시연 계정 비밀번호는 위 파일의 SEED_USER_PASSWORD 입니다."
