# PowerShell 7. The signing key is protected by Windows DPAPI for the publisher only.
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot 'dist/ScreenShare.exe'
$protected = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot '.work/ScreenShare.dpapi'))
$secret = [Security.Cryptography.ProtectedData]::Unprotect($protected,$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
$key = [Security.Cryptography.ECDsa]::Create()
try {
    $used = 0
    $key.ImportPkcs8PrivateKey($secret,[ref]$used)
    $pub = [Convert]::ToBase64String($key.ExportSubjectPublicKeyInfo())
    if(!(Get-Content -Raw (Join-Path $PSScriptRoot 'ReleaseKey.cs')).Contains($pub)){throw 'Chave de publicação incompatível.'}
    $data = [IO.File]::ReadAllBytes($build)
    $signature = $key.SignData($data,[Security.Cryptography.HashAlgorithmName]::SHA256)
    if(!$key.VerifyData($data,$signature,[Security.Cryptography.HashAlgorithmName]::SHA256)){throw 'Assinatura inválida.'}
    [IO.File]::WriteAllBytes("$build.sig",$signature)
    (Get-FileHash $build).Hash
} finally {
    [Array]::Clear($secret,0,$secret.Length)
    $key.Dispose()
}
