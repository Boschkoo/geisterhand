# Testreihe über MCP (stdio) gegen eine geisterhand.exe. Alles läuft auf dem versteckten Bildschirm.
# Start ohne Konsolenfenster:
#   conhost.exe --headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File reihe.ps1 -exe C:\...\geisterhand.exe -version 0.13.0 -ergebnis C:\...\ergebnis.txt
# -version ist die Version, die sich über MCP melden muss (Program.Version). Rückgabewert: Zahl der Fehler.
#
# Was testfenster.ps1 bereitstellen muss (Titel "GH Testfenster"):
#   Knöpfe: Zaehlen, Gesperrter Knopf (aus), Dialog oeffnen (Fenster "GH Dialog ..." mit Knopf "Dialog schliessen"), Titel aendern ("GH Testfenster 2")
#   Felder: Textfeld, Kennwort (Inhalt "streng-geheim"), Kaestchen, Auswahlfeld (Rot, Gruen, Blau), Regler (0 bis 100), Liste (Eintrag 01 bis 40), Baum (Wurzel > Blatt 1, Blatt 2)
#   Menüleiste: Datei > Neu, Speichern, Drucken (aus); Ansicht > Zoom > Gross, Klein.  Rechtsklick auf "Rechtsklickfeld": Kopieren, Einfuegen
#   Kasten "Zeilen": "Zeile A" bis "Zeile E" mit je einem Knopf "Loeschen"; dazu "Zeile einfuegen" (oben) und "Zeile C entfernen"
#   Liste ohne Namen: "Posten 1" bis "Posten 3" mit je einem Knopf "Weg"; dazu "Posten einfuegen" (oben) und "Nur Posten 3 lassen"
#   Standzeilen "Wort: Wert": Zaehler, Textinhalt, Passwortlaenge, Haken (an/aus), Gewaehlt, Listenwahl, Baumwahl, Reglerstand, Menuewahl,
#   Kontextwahl, Letzte Zeile, Letzter Posten, Treffer (zählt jeden Knopf in den beiden Listen)
param([string]$exe = '', [string]$version = '', [string]$ergebnis = '')

$ErrorActionPreference = 'Stop'
$uhr = [Diagnostics.Stopwatch]::StartNew()
$fristMs = 132000              # danach nur noch aufräumen, damit die ganze Reihe unter 150 s bleibt
$anzahlOk = 0
$anzahlFehler = 0
$datei = $null
$mcp = $null
$lese = $null
$zu = $false
$haengt = $false
$letzteId = 0
$antworten = @{}
$abgebrochen = @()
$gestartet = $false
$H = ''

# ---------------------------------------------------------------- Ausgabe

function Schreib([string]$t) {
    try { [Console]::Out.WriteLine($t) } catch { }
    if ($script:datei -ne $null) { $script:datei.WriteLine($t) }
}

function Kurz([string]$t) {
    $t = ($t -replace '\s*\r?\n\s*', ' / ').Trim()
    if ($t.Length -gt 600) { $t = $t.Substring(0, 600) + '...' }
    return $t
}

function Pruefe([string]$name, [bool]$gut, [string]$antwort) {
    if ($gut) { $script:anzahlOk++; Schreib ('ok ' + $name) }
    else { $script:anzahlFehler++; Schreib ('FEHLER ' + $name + ' :: ' + (Kurz $antwort)) }
}

# ---------------------------------------------------------------- MCP

function StarteMcp {
    $i = New-Object Diagnostics.ProcessStartInfo
    $i.FileName = $script:exe
    $i.Arguments = 'mcp'
    $i.UseShellExecute = $false
    $i.CreateNoWindow = $true
    $i.RedirectStandardInput = $true
    $i.RedirectStandardOutput = $true
    $i.StandardOutputEncoding = New-Object Text.UTF8Encoding($false)
    $script:mcp = [Diagnostics.Process]::Start($i)
    $script:lese = $null
    $script:zu = $false
    $script:haengt = $false
    $script:antworten = @{}
}

function BeendeMcp {
    if ($script:mcp -eq $null) { return }
    try { $script:mcp.StandardInput.Close() } catch { }
    try { if (-not $script:mcp.WaitForExit(5000)) { $script:mcp.Kill() } } catch { }
    $script:mcp = $null
}

function Sende($nachricht) {
    # Rohe Bytes: Der StreamWriter von Windows PowerShell nähme die Zeichentabelle der Konsole statt UTF-8.
    $b = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $nachricht -Compress -Depth 10) + "`n")
    $s = $script:mcp.StandardInput.BaseStream
    $s.Write($b, 0, $b.Length)
    $s.Flush()
}

function Auftrag([string]$methode, $angaben) {
    $script:letzteId++
    Sende @{ jsonrpc = '2.0'; id = $script:letzteId; method = $methode; params = $angaben }
    return $script:letzteId
}

# Nimmt höchstens eine Zeile an und legt sie unter ihrer Nummer ab. Antworten dürfen in beliebiger Reihenfolge kommen.
function Lies([int]$ms) {
    if ($script:zu) { return }
    if ($script:lese -eq $null) { $script:lese = $script:mcp.StandardOutput.ReadLineAsync() }
    $da = $false
    try { $da = $script:lese.Wait([Math]::Max(0, $ms)) } catch { $script:zu = $true; return }
    if (-not $da) { return }
    $zeile = $script:lese.Result
    $script:lese = $null
    if ($zeile -eq $null) { $script:zu = $true; return }
    if ($zeile.Trim().Length -eq 0) { return }
    $o = ConvertFrom-Json -InputObject $zeile
    if ($o.id -ne $null) { $script:antworten[[string]$o.id] = $o }
}

function Warte([int]$id, [int]$ms) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    $k = [string]$id
    while (-not $script:antworten.ContainsKey($k) -and -not $script:zu -and $t.ElapsedMilliseconds -lt $ms) {
        Lies ([int][Math]::Min(200, $ms - $t.ElapsedMilliseconds))
    }
    if ($script:antworten.ContainsKey($k)) { return $script:antworten[$k] }
    return $null
}

function Rufe([string]$werkzeug, $angaben, [int]$sek = 20) {
    $ms = [int][Math]::Min($sek * 1000, $script:fristMs - $script:uhr.ElapsedMilliseconds)
    if ($ms -le 0) { throw 'Die Zeit für die Reihe ist um.' }
    $id = Auftrag 'tools/call' @{ name = $werkzeug; arguments = $angaben }
    $a = Warte $id $ms
    if ($a -eq $null) {
        $script:haengt = $true
        if ($script:zu) { throw ($werkzeug + ': geisterhand.exe hat sich beendet.') }
        throw ($werkzeug + ': keine Antwort nach ' + $ms + ' ms.')
    }
    $r = @{ Text = ''; Fehler = $true; Bild = $false }
    if ($a.error -ne $null) { $r.Text = 'MCP-Fehler: ' + $a.error.message; return $r }
    foreach ($teil in @($a.result.content)) {
        if ($teil.type -eq 'text') { $r.Text += [string]$teil.text }
        if ($teil.type -eq 'image') { $r.Bild = ([string]$teil.data).Length -gt 2000 }
    }
    $r.Fehler = [bool]$a.result.isError
    # Den Stopp-Schalter drückt nur der Nutzer. Dann ist auch für die Testreihe Schluss.
    if ($r.Fehler -and $r.Text -match '\[(Art|Kind): angehalten') { throw 'Der Nutzer hat Geisterhand angehalten.' }
    return $r
}

# ---------------------------------------------------------------- Testfenster

function Handle([string]$titel, [int]$sek) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $r = Rufe 'schirm' @{ aktion = 'fenster' }
        $m = [regex]::Match($r.Text, '(?m)^(0x[0-9A-Fa-f]+) \S+ "' + [regex]::Escape($titel))
        if ($m.Success) { return $m.Groups[1].Value }
        if ($t.Elapsed.TotalSeconds -ge $sek) { return '' }
        Start-Sleep -Milliseconds 250
    }
}

function Stand([string]$wort) {
    $r = Rufe 'lesen' @{ fenster = $script:H; suche = ($wort + ':'); alles = $true }
    $m = [regex]::Match($r.Text, '"' + [regex]::Escape($wort) + ': ?([^"\r\n]*)"')
    if ($m.Success) { return $m.Groups[1].Value }
    return '(nicht gefunden) ' + $r.Text
}

function WarteStand([string]$wort, [string]$soll) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        $ist = Stand $wort
        if ($ist -eq $soll -or $t.ElapsedMilliseconds -gt 2500) { return $ist }
        Start-Sleep -Milliseconds 100
    }
}

# Der Schritt muss ohne Fehler durchgehen, und das Testfenster muss ihn bemerkt haben.
function PruefeStand([string]$name, $r, [string]$wort, [string]$soll) {
    $ist = WarteStand $wort $soll
    Pruefe $name ((-not $r.Fehler) -and $ist -eq $soll) ($wort + ' ist "' + $ist + '" statt "' + $soll + '"; ' + $r.Text)
}

function Ziel([string]$name, [string]$typ, $weitere) {
    $a = @{ fenster = $script:H; name = $name; typ = $typ }
    if ($weitere -ne $null) { foreach ($k in $weitere.Keys) { $a[$k] = $weitere[$k] } }
    return $a
}

function Nummern([string]$knopf) {
    $r = Rufe 'lesen' @{ fenster = $script:H; suche = $knopf; typ = 'Button'; alles = $true }
    return @([regex]::Matches($r.Text, '(?m)^\s*(\d+) Button "' + [regex]::Escape($knopf) + '"') | ForEach-Object { [int]$_.Groups[1].Value })
}

# Drückt eine Nummer und sagt, welche Zeile das Testfenster gemeldet hat: ihr Name, "veraltet" oder "nichts".
function Druecke([int]$nr, [string]$wort) {
    $vorher = Stand 'Treffer'
    $r = Rufe 'druecken' @{ nr = $nr }
    $t = [Diagnostics.Stopwatch]::StartNew()
    # Auch nach einer Fehlermeldung kurz nachsehen: Es könnte trotzdem ein Knopf getroffen worden sein.
    $hoechstens = 2500
    if ($r.Fehler) { $hoechstens = 300 }
    $jetzt = $vorher
    while ($jetzt -eq $vorher -and $t.ElapsedMilliseconds -lt $hoechstens) { Start-Sleep -Milliseconds 100; $jetzt = Stand 'Treffer' }
    $wer = 'nichts'
    if ($jetzt -ne $vorher) { $wer = Stand $wort }
    elseif ($r.Text -match '\[(Art|Kind): nummer_veraltet') { $wer = 'veraltet' }
    return @{ Wer = $wer; Text = 'getroffen: ' + $wer + '; ' + $r.Text }
}

# ---------------------------------------------------------------- Abbruch und ping

function PruefeAbbruch([string]$wo, $angaben) {
    $id = Auftrag 'tools/call' @{ name = 'warten'; arguments = $angaben }
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.ElapsedMilliseconds -lt 1000) { Lies 100 }
    $frueh = $script:antworten.ContainsKey([string]$id)
    Pruefe ('warten läuft (' + $wo + ')') (-not $frueh) 'warten hat schon vor dem Abbruch geantwortet'

    $t = [Diagnostics.Stopwatch]::StartNew()
    $p = Warte (Auftrag 'ping' @{}) 5000
    $ms = $t.ElapsedMilliseconds
    Pruefe ('ping während warten sofort beantwortet (' + $wo + ')') ($p -ne $null -and $p.error -eq $null -and $ms -lt 500) ('nach ' + $ms + ' ms')

    # Auf den abgebrochenen Auftrag kommt keine Antwort. Wann er zu Ende ist, zeigt der nächste: Aufträge laufen nacheinander.
    $script:abgebrochen += $id
    $t = [Diagnostics.Stopwatch]::StartNew()
    Sende @{ jsonrpc = '2.0'; method = 'notifications/cancelled'; params = @{ requestId = $id; reason = 'Testreihe' } }
    $n = Warte (Auftrag 'tools/list' @{}) 8000
    $ms = $t.ElapsedMilliseconds
    Pruefe ('Abbruch beendet warten in unter 2 s (' + $wo + ')') ($n -ne $null -and $ms -lt 2000) ('nach ' + $ms + ' ms')
    if ($n -eq $null) { $script:haengt = $true; throw 'Nach dem Abbruch kommt nichts mehr.' }

    $r = Rufe 'warten' @{ fenster = $script:H; suche = 'Zaehlen'; typ = 'Button'; sekunden = 5 }
    Pruefe ('nächster Auftrag läuft normal (' + $wo + ')') ((-not $r.Fehler) -and $r.Text -match '^Da nach') $r.Text
}

# ---------------------------------------------------------------- Vorbereitung

# Ein leerer Arbeitsprozess von einer anderen exe mit derselben Version würde sonst die Aufträge annehmen, und die Reihe prüfte altes Programm.
function BeendeLeerenDienst([string]$v) {
    $c = New-Object IO.Pipes.NamedPipeClientStream('.', ('geisterhand-schirm-' + $v), [IO.Pipes.PipeDirection]::InOut)
    try {
        $c.Connect(300)
        $b = [Text.Encoding]::UTF8.GetBytes('{"w":"ende","p":{}}' + "`n")
        $c.Write($b, 0, $b.Length)
        $c.Flush()
        Start-Sleep -Milliseconds 800
    } catch { } finally { $c.Dispose() }
}

function PruefeGrundlagen {
    $a = Warte (Auftrag 'initialize' @{ protocolVersion = '2025-06-18'; capabilities = @{}; clientInfo = @{ name = 'testreihe'; version = '1' } }) 20000
    if ($a -eq $null) { $script:haengt = $true; throw 'initialize: keine Antwort.' }
    Sende @{ jsonrpc = '2.0'; method = 'notifications/initialized' }
    $v = [string]$a.result.serverInfo.version
    if ($script:version -ne '') { Pruefe ('Version ' + $script:version) ($v -eq $script:version) ('gemeldet wird ' + $v) }

    $a = Warte (Auftrag 'tools/list' @{}) 10000
    $da = @($a.result.tools | ForEach-Object { $_.name })
    $fehlt = @('fenster', 'lesen', 'druecken', 'schreiben', 'text', 'tasten', 'klick', 'rollen', 'bild', 'schirm', 'warten', 'menue', 'folge' | Where-Object { $da -notcontains $_ })
    Pruefe 'Werkzeugliste vollständig' ($fehlt.Count -eq 0) ('es fehlen: ' + ($fehlt -join ', '))

    # Liegt dort schon etwas, arbeitet vielleicht gerade jemand damit. Das Aufräumen am Ende würde es schließen.
    $r = Rufe 'schirm' @{ aktion = 'fenster' }
    if ($r.Fehler -or $r.Text -match '(?m)^0x') { throw ('Der versteckte Bildschirm ist nicht leer, die Reihe rührt ihn nicht an. ' + $r.Text) }
    BeendeLeerenDienst $v
    return $v
}

function StarteTestfenster([string]$v) {
    $skript = Join-Path $PSScriptRoot 'testfenster.ps1'
    if (-not (Test-Path -LiteralPath $skript)) { throw ('Es fehlt ' + $skript) }
    $script:gestartet = $true
    $r = Rufe 'schirm' @{
        aktion = 'start'
        pfad = (Join-Path $env:SystemRoot 'System32\conhost.exe')
        argumente = ('--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + $skript + '"')
    } 25
    $script:H = Handle 'GH Testfenster' 20
    Pruefe 'Testfenster liegt auf dem versteckten Bildschirm' ($script:H -ne '') $r.Text
    if ($script:H -eq '') { throw 'Ohne Testfenster geht es nicht weiter.' }

    $dienste = @(Get-CimInstance Win32_Process -Filter ("Name='" + (Split-Path $script:exe -Leaf) + "'") |
        Where-Object { $_.CommandLine -match 'schirmdienst' -and $_.CommandLine -match ([regex]::Escape($v) + '\s*$') } | ForEach-Object { $_.ExecutablePath })
    Pruefe 'Arbeitsprozess gehört zur geprüften exe' ($dienste -contains $script:exe) ('es läuft: ' + ($dienste -join '; '))
}

# ---------------------------------------------------------------- Prüfungen

function PruefeElemente {
    $r = Rufe 'lesen' @{ fenster = $script:H; alles = $true }
    $fehlt = @('Button "Zaehlen"', 'Edit', 'CheckBox "Kaestchen"', 'ComboBox', 'ListItem "Eintrag 01"', 'TreeItem "Wurzel"', 'Slider', 'MenuItem "Datei"', 'Button "Loeschen"' |
        Where-Object { -not $r.Text.Contains($_) })
    Pruefe 'lesen zeigt alle Arten von Elementen' ($fehlt.Count -eq 0) ('es fehlen: ' + ($fehlt -join ', ') + '; ' + $r.Text)
    Pruefe 'deaktivierter Knopf ist als [aus] zu sehen' ($r.Text -match 'Button "Gesperrter Knopf" \[aus\]') $r.Text

    $r = Rufe 'druecken' (Ziel 'Zaehlen' 'Button' $null)
    PruefeStand 'Knopf drücken' $r 'Zaehler' '1'
    $r = Rufe 'klick' (Ziel 'Zaehlen' 'Button' $null)
    PruefeStand 'Knopf per Klick' $r 'Zaehler' '2'
    $r = Rufe 'druecken' (Ziel 'Gesperrter Knopf' 'Button' $null)
    $ist = Stand 'Zaehler'
    Pruefe 'deaktivierter Knopf wird abgelehnt' ($r.Fehler -and $r.Text -match '\[(Art|Kind): deaktiviert' -and $ist -eq '2') ('Zaehler ' + $ist + '; ' + $r.Text)

    $r = Rufe 'schreiben' (Ziel 'Textfeld' 'Edit' @{ text = 'Grüße, 5 €' })
    PruefeStand 'Textfeld füllen' $r 'Textinhalt' 'Grüße, 5 €'
    $r = Rufe 'text' (Ziel 'Textfeld' 'Edit' $null)
    Pruefe 'Textfeld auslesen' ((-not $r.Fehler) -and $r.Text.StartsWith('Grüße, 5 €')) $r.Text
    $r = Rufe 'schreiben' (Ziel 'Textfeld' 'Edit' @{ text = '' })
    $r = Rufe 'tasten' (Ziel 'Textfeld' 'Edit' @{ text = 'getippt' })
    PruefeStand 'ins Textfeld tippen' $r 'Textinhalt' 'getippt'

    $r = Rufe 'druecken' (Ziel 'Kaestchen' 'CheckBox' $null)
    PruefeStand 'Kästchen ankreuzen' $r 'Haken' 'an'
    $r = Rufe 'druecken' (Ziel 'Kaestchen' 'CheckBox' $null)
    PruefeStand 'Kästchen wieder leeren' $r 'Haken' 'aus'

    # Welcher Weg bei einem Auswahlfeld geht, hängt vom Programm ab. Einer davon muss gehen.
    $r = Rufe 'schreiben' (Ziel 'Auswahlfeld' 'ComboBox' @{ text = 'Gruen' })
    $weg = 'schreiben'
    $wege = $r.Text
    if ((WarteStand 'Gewaehlt' 'Gruen') -ne 'Gruen') {
        $weg = 'aufklappen und wählen'
        $r = Rufe 'folge' @{ schritte = @((@{ werkzeug = 'druecken' } + (Ziel 'Auswahlfeld' 'ComboBox' @{ aktion = 'aufklappen' })), (@{ werkzeug = 'druecken' } + (Ziel 'Gruen' 'ListItem' @{ aktion = 'waehlen' }))) }
        $wege += ' | ' + $r.Text
    }
    if ((WarteStand 'Gewaehlt' 'Gruen') -ne 'Gruen') {
        $weg = 'Pfeiltaste'
        $r = Rufe 'tasten' (Ziel 'Auswahlfeld' 'ComboBox' @{ taste = 'runter' })
        $wege += ' | ' + $r.Text
    }
    $ist = WarteStand 'Gewaehlt' 'Gruen'
    Pruefe ('Auswahlfeld stellen (' + $weg + ')') ($ist -eq 'Gruen') ('Gewaehlt ist ' + $ist + '; ' + $wege)

    $r = Rufe 'druecken' (Ziel 'Eintrag 03' 'ListItem' @{ aktion = 'waehlen' })
    PruefeStand 'Listeneintrag wählen' $r 'Listenwahl' 'Eintrag 03'
    $r = Rufe 'rollen' (Ziel 'Eintrag 03' 'ListItem' @{ richtung = 'runter' })
    Pruefe 'Liste rollen' ((-not $r.Fehler) -and $r.Text -match '^Gerollt') $r.Text

    $r = Rufe 'druecken' (Ziel 'Wurzel' 'TreeItem' @{ aktion = 'aufklappen' })
    $l = Rufe 'lesen' @{ fenster = $script:H; typ = 'TreeItem'; alles = $true }
    Pruefe 'Baum aufklappen' ((-not $r.Fehler) -and $l.Text -match 'TreeItem "Wurzel".*\[offen\]') ($r.Text + '; ' + $l.Text)
    $r = Rufe 'druecken' (Ziel 'Blatt 2' 'TreeItem' @{ aktion = 'waehlen' })
    PruefeStand 'Blatt im Baum wählen' $r 'Baumwahl' 'Blatt 2'

    $r = Rufe 'schreiben' (Ziel 'Regler' 'Slider' @{ text = '70' })
    PruefeStand 'Regler stellen' $r 'Reglerstand' '70'

    $r = Rufe 'bild' @{ fenster = $script:H }
    Pruefe 'Bild vom Fenster' ((-not $r.Fehler) -and $r.Bild) $r.Text
}

function PruefePasswort {
    $r = Rufe 'lesen' @{ fenster = $script:H; alles = $true }
    Pruefe 'Passwort ist beim Lesen verdeckt' ($r.Text.Contains('=‹Passwort›') -and -not $r.Text.Contains('streng-geheim')) $r.Text
    $r = Rufe 'text' (Ziel 'Kennwort' 'Edit' $null)
    Pruefe 'text gibt das Passwort nicht heraus' ($r.Text.Contains('Passwort') -and -not $r.Text.Contains('streng-geheim')) $r.Text
    $r = Rufe 'schreiben' (Ziel 'Kennwort' 'Edit' @{ text = 'x' })
    Pruefe 'schreiben ins Passwortfeld gesperrt' ($r.Fehler -and $r.Text -match '\[(Art|Kind): nur_nutzer') $r.Text
    $r = Rufe 'tasten' (Ziel 'Kennwort' 'Edit' @{ text = 'x' })
    Pruefe 'tasten ins Passwortfeld gesperrt' ($r.Fehler -and $r.Text -match '\[(Art|Kind): nur_nutzer') $r.Text
    Start-Sleep -Milliseconds 300
    $ist = Stand 'Passwortlaenge'
    Pruefe 'Passwortfeld ist unverändert' ($ist -eq '13') ('Passwortlaenge ' + $ist)
}

function PruefeMenues {
    $r = Rufe 'menue' @{ fenster = $script:H }
    Pruefe 'Menüleiste lesen' ((-not $r.Fehler) -and $r.Text -match 'Speichern' -and $r.Text -match 'Drucken \[aus\]' -and $r.Text -match 'Gross') $r.Text
    $r = Rufe 'menue' @{ fenster = $script:H; waehlen = 'Datei > Speichern' }
    PruefeStand 'Menüpunkt wählen' $r 'Menuewahl' 'Speichern'
    $r = Rufe 'menue' @{ fenster = $script:H; waehlen = 'Ansicht > Zoom > Gross' }
    PruefeStand 'Menüpunkt im Untermenü wählen' $r 'Menuewahl' 'Gross'
    $r = Rufe 'menue' @{ fenster = $script:H; waehlen = 'Datei > Drucken' }
    Pruefe 'deaktivierter Menüpunkt wird abgelehnt' ($r.Fehler -and $r.Text -match '\[(Art|Kind): deaktiviert') $r.Text

    $k = Rufe 'klick' (Ziel 'Rechtsklickfeld' 'Text' @{ rechts = $true })
    $t = [Diagnostics.Stopwatch]::StartNew()
    do { Start-Sleep -Milliseconds 150; $r = Rufe 'menue' @{ fenster = $script:H } } while ($r.Text -notmatch 'Offenes Aufklappmen' -and $t.ElapsedMilliseconds -lt 2500)
    $offen = $r.Text -match 'Offenes Aufklappmen'
    Pruefe 'Rechtsklick-Menü geht auf' ($offen -and $r.Text -match 'Einfuegen') ($k.Text + '; ' + $r.Text)
    if ($offen) {
        $r = Rufe 'menue' @{ fenster = $script:H; waehlen = 'Einfuegen' }
        PruefeStand 'Eintrag im Rechtsklick-Menü wählen' $r 'Kontextwahl' 'Einfuegen'
        # Bliebe das Menü offen, liefen alle weiteren Schritte ins Leere.
        $r = Rufe 'menue' @{ fenster = $script:H }
        if ($r.Text -match 'Offenes Aufklappmen') { [void](Rufe 'tasten' @{ fenster = $script:H; taste = 'esc' }) }
    }
}

function PruefeDanach {
    $r = Rufe 'druecken' (Ziel 'Dialog oeffnen' 'Button' $null)
    Pruefe 'Danach: meldet das neue Fenster' ($r.Text -match 'Danach: .*neues Fenster 0x[0-9A-F]+ \S+ "GH Dialog') $r.Text
    $d = Handle 'GH Dialog' 3
    Pruefe 'Dialog ist da' ($d -ne '') $r.Text
    if ($d -ne '') {
        $r = Rufe 'druecken' @{ fenster = $d; name = 'Dialog schliessen'; typ = 'Button' }
        Pruefe 'Danach: meldet das geschlossene Fenster' ($r.Text -match 'Danach: .*das Fenster ist zu') $r.Text
    }
    $r = Rufe 'druecken' (Ziel 'Titel aendern' 'Button' $null)
    Pruefe 'Danach: meldet den neuen Titel' ($r.Text -match 'Danach: .*Titel jetzt "GH Testfenster 2"') $r.Text
}

function PruefeNummern {
    $n = @(Nummern 'Loeschen')
    Pruefe 'fünf gleichnamige Knöpfe gelesen' ($n.Count -eq 5) ('gefunden: ' + $n.Count)
    if ($n.Count -eq 5) {
        $e = Druecke $n[2] 'Letzte Zeile'
        Pruefe 'Nummer trifft ihre Zeile (C)' ($e.Wer -eq 'Zeile C') $e.Text
        $r = Rufe 'druecken' (Ziel 'Zeile einfuegen' 'Button' $null)
        $neu = @(Nummern 'Loeschen')
        Pruefe 'neue Zeile ist da' ($neu.Count -eq 6) ('Knöpfe: ' + $neu.Count + '; ' + $r.Text)
        foreach ($i in 0, 2, 4) {
            $soll = 'Zeile ' + 'ABCDE'[$i]
            $e = Druecke $n[$i] 'Letzte Zeile'
            Pruefe ('nach dem Einfügen trifft die alte Nummer weiter ' + $soll) ($e.Wer -eq $soll) $e.Text
        }
        $l = Rufe 'lesen' @{ fenster = $script:H; suche = 'Zeile C'; typ = 'Text'; alles = $true }
        $m = [regex]::Match($l.Text, '(?m)^\s*(\d+) Text "Zeile C"')
        $r = Rufe 'druecken' (Ziel 'Zeile C entfernen' 'Button' $null)
        Start-Sleep -Milliseconds 300
        $e = Druecke $n[2] 'Letzte Zeile'
        Pruefe 'Knopf einer gelöschten Zeile wird als nummer_veraltet gemeldet' ($e.Wer -eq 'veraltet') $e.Text
        if ($m.Success) { $r = Rufe 'text' @{ nr = [int]$m.Groups[1].Value } } else { $r = $l }
        Pruefe 'gelöschtes einmaliges Element wird als nummer_veraltet gemeldet' ($m.Success -and $r.Fehler -and $r.Text -match '\[(Art|Kind): nummer_veraltet') $r.Text
    }

    # Liste ohne Namen, wie in vielen Webseiten: Hier hilft nur die Zeile selbst beim Wiederfinden.
    $n = @(Nummern 'Weg')
    Pruefe 'drei Knöpfe in der Liste ohne Namen gelesen' ($n.Count -eq 3) ('gefunden: ' + $n.Count)
    if ($n.Count -eq 3) {
        [void](Rufe 'druecken' (Ziel 'Posten einfuegen' 'Button' $null))
        Start-Sleep -Milliseconds 300
        $e = Druecke $n[1] 'Letzter Posten'
        Pruefe 'Liste ohne Namen: nach dem Einfügen nie eine falsche Zeile' ($e.Wer -eq 'Posten 2' -or $e.Wer -eq 'veraltet') $e.Text
        Pruefe 'Liste ohne Namen: alte Nummer trifft weiter dieselbe Zeile' ($e.Wer -eq 'Posten 2') $e.Text
        # Bleibt von mehreren gleichen Knöpfen nur einer übrig, ist er trotzdem nicht der gemeinte.
        $n = @(Nummern 'Weg')
        [void](Rufe 'druecken' (Ziel 'Nur Posten 3 lassen' 'Button' $null))
        Start-Sleep -Milliseconds 300
        $e = Druecke $n[1] 'Letzter Posten'
        Pruefe 'alte Nummer trifft nicht den letzten übrig gebliebenen Knopf' ($e.Wer -eq 'veraltet') $e.Text
    }
}

function PruefeSeite {
    $seite = ([Uri](Join-Path $PSScriptRoot 'lang.html')).AbsoluteUri
    $r = Rufe 'schirm' @{ aktion = 'edge'; url = $seite } 35
    $w = ''
    if (-not $r.Fehler) { $w = Handle 'GH Lange Seite' 12 }
    Pruefe 'lange Seite geht in Edge auf' ($w -ne '') $r.Text
    if ($w -eq '') { return }

    $t = [Diagnostics.Stopwatch]::StartNew()
    do { $r = Rufe 'lesen' @{ fenster = $w } 25; $fertig = $r.Text -match 'Kapitel 8'; if (-not $fertig) { Start-Sleep -Milliseconds 400 } } while (-not $fertig -and $t.Elapsed.TotalSeconds -lt 8)
    $u = $r.Text
    Pruefe 'lange Seite kommt als Übersicht' ($u -match 'Übersicht einer langen Seite' -and $u -notmatch 'Absatz \d') $u
    $k = [regex]::Matches($u, '"Kapitel \d" \(Überschrift\)').Count
    $v = [regex]::Matches($u, 'Hyperlink "Verweis \d"').Count
    Pruefe 'Übersicht enthält alle Überschriften und Links' ($k -eq 8 -and $v -eq 8) ('Überschriften ' + $k + ', Links ' + $v + '; ' + $u)
    $fehlt = @('Edit "Vorname"', 'CheckBox "Zustimmen"', 'ComboBox "Farbe"', 'Button "Absenden"' | Where-Object { -not $u.Contains($_) })
    Pruefe 'Übersicht enthält alle Felder' ($fehlt.Count -eq 0) ('es fehlen: ' + ($fehlt -join ', '))

    $r = Rufe 'lesen' @{ fenster = $w; max = 250 } 25
    $fehlt = @(1..152 | Where-Object { -not $r.Text.Contains('"Absatz ' + $_.ToString('000')) })
    Pruefe 'mit max=250 kommt die Seite vollständig' ($fehlt.Count -eq 0 -and $r.Text -notmatch 'weitere Zeilen') ('es fehlen ' + $fehlt.Count + ' Absätze: ' + ($fehlt -join ','))
}

# ---------------------------------------------------------------- Ablauf

try {
    if ($ergebnis -ne '') { $datei = New-Object IO.StreamWriter($ergebnis, $false, (New-Object Text.UTF8Encoding($true))); $datei.AutoFlush = $true }
    if ($exe -eq '' -or -not (Test-Path -LiteralPath $exe)) { throw ('Die Angabe -exe fehlt oder stimmt nicht: ' + $exe) }
    $exe = (Resolve-Path -LiteralPath $exe).ProviderPath
    StarteMcp
    $v = PruefeGrundlagen
    StarteTestfenster $v
    # Jede Gruppe für sich: Stolpert eine, laufen die anderen trotzdem. Hängt Geisterhand, ist Schluss.
    foreach ($gruppe in 'PruefeElemente', 'PruefePasswort', 'PruefeMenues', 'PruefeDanach', 'PruefeNummern', 'PruefeSeite') {
        try { & $gruppe } catch { Pruefe $gruppe $false $_.Exception.Message; if ($haengt -or $zu -or $_.Exception.Message -match 'angehalten') { throw 'Reihe vorzeitig beendet.' } }
    }
    PruefeAbbruch 'normal' @{ titel = 'GH gibt es nicht 4711'; sekunden = 60 }
    PruefeAbbruch 'versteckter Bildschirm' @{ fenster = $H; suche = 'GH gibt es nicht 4711'; sekunden = 60 }
    $t = [Diagnostics.Stopwatch]::StartNew()
    while ($t.ElapsedMilliseconds -lt 1000) { Lies 100 }
    $doch = @($abgebrochen | Where-Object { $antworten.ContainsKey([string]$_) })
    Pruefe 'keine Antwort auf abgebrochene Aufträge' ($doch.Count -eq 0) ('Antwort kam auf: ' + ($doch -join ', '))
}
catch { Pruefe 'Ablauf' $false $_.Exception.Message }
finally {
    try {
        if ($gestartet) {
            $fristMs = $uhr.ElapsedMilliseconds + 14000
            # Hängt der bisherige Anschluss, räumt ein frischer auf.
            if ($haengt -or $zu -or $mcp -eq $null) { BeendeMcp; StarteMcp }
            [void](Rufe 'schirm' @{ aktion = 'aufraeumen' } 10)
            $r = Rufe 'schirm' @{ aktion = 'fenster' } 4
            Pruefe 'aufgeräumt' ((-not $r.Fehler) -and $r.Text -notmatch '(?m)^0x') $r.Text
            # aufraeumen beendet den Arbeitsprozess nur, wenn noch ein Fenster da war. Bliebe er liegen, wäre die exe gesperrt.
            if ($v -and $r.Text -notmatch '(?m)^0x') { BeendeLeerenDienst $v }
        }
    }
    catch { Pruefe 'aufgeräumt' $false $_.Exception.Message }
    BeendeMcp
    $s = [int]$uhr.Elapsed.TotalSeconds
    Pruefe ('Reihe unter 150 s (' + $s + ' s)') ($s -lt 150) ''
    Schreib ('fertig: ' + $anzahlOk + ' ok, ' + $anzahlFehler + ' Fehler')
    if ($datei -ne $null) { $datei.Dispose() }
}
exit $anzahlFehler
