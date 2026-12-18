# Produces a test fixture from a real legacy database.xml: Telegram bot tokens, chat ids, bot names, mail
# credentials/addresses are replaced by stable fakes. The script never prints the original values and fails
# if any of them is still present in the output.
#   powershell -File tools\sanitize-legacy-database.ps1 -Source <real database.xml> -Destination <fixture.xml>
param(
    [Parameter(Mandatory)][string]$Source,
    [Parameter(Mandatory)][string]$Destination
)
$ErrorActionPreference = 'Stop'

[xml]$doc = Get-Content -LiteralPath $Source -Raw -Encoding UTF8
$originals = New-Object System.Collections.Generic.List[string]
$maps = @{ Token = @{}; chatID = @{}; BotName = @{}; Text = @{} }

function Get-Fake([string]$kind, [string]$value) {
    if (-not $maps[$kind].ContainsKey($value)) {
        $n = $maps[$kind].Count + 1
        $maps[$kind][$value] = switch ($kind) {
            'Token'   { '10000000{0}:FakeTokenFakeTokenFakeTokenFake{1:00}' -f $n, $n }
            'chatID'  { '90000000{0}' -f $n }
            'BotName' { 'FakeBot{0}' -f $n }
            default   { 'masked-{0}-{1}' -f $kind, $n }
        }
    }
    $originals.Add($value)
    return $maps[$kind][$value]
}

# elements that carry secrets or personal data, mapped to the fake kind
$rules = @{
    Token = 'Token'; chatID = 'chatID'; BotName = 'BotName'
    Password = 'Text'; UserName = 'Text'; FromAddress = 'Text'; ToAddress = 'Text'; SMTPServerName = 'Text'
    HostName = 'Text'
}
foreach ($name in $rules.Keys) {
    foreach ($node in $doc.SelectNodes("//$name")) {
        if ($node.InnerText.Length -gt 0) { $node.InnerText = Get-Fake $rules[$name] $node.InnerText }
    }
}
# bot names (and other replaced values) also show up inside user-typed free text such as response names
foreach ($kind in 'BotName', 'Text') {
    foreach ($orig in ($maps[$kind].Keys | Sort-Object Length -Descending)) {
        if ($orig.Length -lt 4) { continue }
        foreach ($t in $doc.SelectNodes('//text()')) {
            if ($t.Value.Contains($orig)) { $t.Value = $t.Value.Replace($orig, $maps[$kind][$orig]) }
        }
    }
}
# tokens that appear inside free text (message templates)
foreach ($node in $doc.SelectNodes('//MessageToSend|//MessageBody|//Subject')) {
    $node.InnerText = [regex]::Replace($node.InnerText, '\b\d{8,11}:[A-Za-z0-9_-]{30,}', '<BOT-TOKEN>')
}

$settings = New-Object System.Xml.XmlWriterSettings
$settings.Indent = $true
$settings.Encoding = New-Object System.Text.UTF8Encoding($true)
$writer = [System.Xml.XmlWriter]::Create($Destination, $settings)
$doc.Save($writer)
$writer.Close()

# safety net: no original value may survive
$out = Get-Content -LiteralPath $Destination -Raw -Encoding UTF8
foreach ($o in ($originals | Select-Object -Unique)) {
    if ($o.Length -ge 4 -and $out.Contains($o)) {
        Remove-Item -LiteralPath $Destination -Force
        throw 'sanitizing failed: an original value is still present (output deleted)'
    }
}
foreach ($m in [regex]::Matches($out, '\b\d{8,11}:[A-Za-z0-9_-]{30,}')) {
    if ($m.Value -notlike '*FakeToken*') {
        Remove-Item -LiteralPath $Destination -Force
        throw 'sanitizing failed: a real token-like value is still present (output deleted)'
    }
}
"sanitized -> $Destination ($($originals.Count) values replaced)"
