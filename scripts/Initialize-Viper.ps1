$ErrorActionPreference = 'Stop'
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$projectRoot = Split-Path -Parent $PSScriptRoot

Push-Location $projectRoot
try {
    Get-Command docker, dotnet | Out-Null
    if (Test-Path '.env') {
        $passwordLine = Get-Content '.env' | Where-Object { $_ -match '^VIPER_DB_PASSWORD=' } | Select-Object -First 1
        if (-not $passwordLine) {
            throw 'В файле .env требуется строка VIPER_DB_PASSWORD=...'
        }
        $dbPassword = $passwordLine.Substring('VIPER_DB_PASSWORD='.Length).Trim()
    }
    else {
        $bytes = New-Object byte[] 18
        $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
        try {
            $rng.GetBytes($bytes)
        }
        finally {
            $rng.Dispose()
        }
        $dbPassword = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
        Set-Content -LiteralPath '.env' -Value "VIPER_DB_PASSWORD=$dbPassword" -Encoding ASCII
    }
    if ([string]::IsNullOrWhiteSpace($dbPassword)) {
        throw 'Задайте пароль PostgreSQL в .env.'
    }

    $previousPassword = [Environment]::GetEnvironmentVariable('VIPER_DB_PASSWORD', 'Process')
    [Environment]::SetEnvironmentVariable('VIPER_DB_PASSWORD', $dbPassword, 'Process')
    try {
        docker compose up -d --build --wait
        if ($LASTEXITCODE -ne 0) {
            throw 'PostgreSQL не запустился. Проверьте Docker Desktop и порт 55432.'
        }
    }
    finally {
        [Environment]::SetEnvironmentVariable('VIPER_DB_PASSWORD', $previousPassword, 'Process')
    }

    $connection = [System.Data.Common.DbConnectionStringBuilder]::new()
    $connection['Host'] = '127.0.0.1'
    $connection['Port'] = '55432'
    $connection['Database'] = 'viper'
    $connection['Username'] = 'viper'
    $connection['Password'] = $dbPassword
    $settings = @{ 'ConnectionStrings:Viper' = $connection.ConnectionString }

    $apiProject = 'Viper.Api/Viper.Api.csproj'
    $existingSecrets = dotnet user-secrets list --project $apiProject
    if ($LASTEXITCODE -ne 0) {
        throw 'Не удалось прочитать локальные настройки API. Проверьте .NET 10 SDK.'
    }
    if (-not ($existingSecrets -match '^Admin:Password = ')) {
        $secret = Read-Host 'Задайте пароль для viper-admin (от 8 символов)' -AsSecureString
        $pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
        try {
            $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer)
            if ($password.Length -lt 8 -or $password.Length -gt 128 -or [string]::IsNullOrWhiteSpace($password)) {
                throw 'Пароль администратора должен содержать от 8 до 128 символов.'
            }
            $settings['Admin:Login'] = 'viper-admin'
            $settings['Admin:Password'] = $password
        }
        finally {
            [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
            $secret.Dispose()
        }
    }

    $settings | ConvertTo-Json -Compress | dotnet user-secrets set --project $apiProject
    if ($LASTEXITCODE -ne 0) {
        throw 'Не удалось сохранить локальные настройки API.'
    }
    Write-Host 'Viper готов к запуску в Rider. Пароль PostgreSQL находится в .env.'
}
finally {
    Pop-Location
}
