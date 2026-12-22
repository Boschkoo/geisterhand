# Testfenster für reihe.ps1: gewöhnliche Windows-Bedienelemente, an denen sich ablesen lässt, was angekommen ist. Hat keine Wirkung nach außen.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()

$form = New-Object Windows.Forms.Form
$form.Text = 'GH Testfenster'
$form.StartPosition = 'Manual'
$form.Location = New-Object Drawing.Point(40, 20)
$form.ClientSize = New-Object Drawing.Size(1100, 760)

$script:stand = @{}
$script:treffer = 0
$script:klicks = 0

function Setze([string]$wort, [string]$wert) { $script:stand[$wort].Text = $wort + ': ' + $wert }

function Neu([string]$art, [string]$name, [int]$x, [int]$y, [int]$b, [int]$h, $eltern) {
    $c = New-Object ('Windows.Forms.' + $art)
    if ($art -eq 'Button' -or $art -eq 'Label' -or $art -eq 'CheckBox' -or $art -eq 'GroupBox') { $c.Text = $name } else { $c.AccessibleName = $name }
    $c.SetBounds($x, $y, $b, $h)
    if ($eltern -eq $null) { $eltern = $script:form }
    $eltern.Controls.Add($c)
    return $c
}

# ---------------------------------------------------------------- Standzeilen
$y = 10
foreach ($w in 'Zaehler', 'Textinhalt', 'Passwortlaenge', 'Haken', 'Gewaehlt', 'Listenwahl', 'Baumwahl', 'Reglerstand', 'Menuewahl', 'Kontextwahl', 'Letzte Zeile', 'Letzter Posten', 'Treffer') {
    $script:stand[$w] = Neu 'Label' ($w + ': ') 840 $y 250 20 $null
    $y += 24
}
Setze 'Zaehler' '0'; Setze 'Haken' 'aus'; Setze 'Treffer' '0'

# ---------------------------------------------------------------- Knöpfe
$k = Neu 'Button' 'Zaehlen' 10 10 120 28 $null
$k.Add_Click({ $script:klicks++; Setze 'Zaehler' ([string]$script:klicks) })
$k = Neu 'Button' 'Gesperrter Knopf' 140 10 130 28 $null
$k.Enabled = $false
$k = Neu 'Button' 'Dialog oeffnen' 280 10 120 28 $null
$k.Add_Click({
    # Nicht aus dem Klick heraus warten: Der Aufrufer bekommt so gleich seine Antwort.
    $d = New-Object Windows.Forms.Form
    $d.Text = 'GH Dialog Frage'
    $d.StartPosition = 'Manual'
    $d.Location = New-Object Drawing.Point(300, 200)
    $d.ClientSize = New-Object Drawing.Size(300, 120)
    $z = New-Object Windows.Forms.Button
    $z.Text = 'Dialog schliessen'
    $z.SetBounds(80, 40, 140, 30)
    $z.Add_Click({ $this.FindForm().Close() })
    $d.Controls.Add($z)
    $d.Show($script:form)
})
$k = Neu 'Button' 'Titel aendern' 410 10 120 28 $null
$k.Add_Click({ $script:form.Text = 'GH Testfenster 2' })

# ---------------------------------------------------------------- Felder
$t = Neu 'TextBox' 'Textfeld' 10 50 260 24 $null
$t.Add_TextChanged({ Setze 'Textinhalt' $this.Text })
$p = Neu 'TextBox' 'Kennwort' 280 50 250 24 $null
$p.UseSystemPasswordChar = $true
$p.Add_TextChanged({ Setze 'Passwortlaenge' ([string]$this.Text.Length) })
$p.Text = 'streng-geheim'
$c = Neu 'CheckBox' 'Kaestchen' 10 84 120 24 $null
$c.Add_CheckedChanged({ if ($this.Checked) { Setze 'Haken' 'an' } else { Setze 'Haken' 'aus' } })
$a = Neu 'ComboBox' 'Auswahlfeld' 140 84 130 24 $null
$a.DropDownStyle = 'DropDownList'
[void]$a.Items.AddRange(@('Rot', 'Gruen', 'Blau'))
$a.SelectedIndex = 0
$a.Add_SelectedIndexChanged({ Setze 'Gewaehlt' ([string]$this.SelectedItem) })
$r = Neu 'TrackBar' 'Regler' 280 84 250 40 $null
$r.Maximum = 100
$r.Add_ValueChanged({ Setze 'Reglerstand' ([string]$this.Value) })
$l = Neu 'ListBox' 'Liste' 10 130 260 180 $null
1..40 | ForEach-Object { [void]$l.Items.Add('Eintrag ' + $_.ToString('00')) }
$l.Add_SelectedIndexChanged({ Setze 'Listenwahl' ([string]$this.SelectedItem) })
$b = Neu 'TreeView' 'Baum' 280 130 250 180 $null
$wurzel = $b.Nodes.Add('Wurzel')
[void]$wurzel.Nodes.Add('Blatt 1')
[void]$wurzel.Nodes.Add('Blatt 2')
$b.Add_AfterSelect({ param($s, $e) Setze 'Baumwahl' $e.Node.Text })

# ---------------------------------------------------------------- Menüs (klassische Windows-Menüs)
$leiste = New-Object Windows.Forms.MainMenu
$wahl = { Setze 'Menuewahl' $this.Text }
$datei = $leiste.MenuItems.Add('Datei')
foreach ($n in 'Neu', 'Speichern', 'Drucken') { $m = New-Object Windows.Forms.MenuItem($n); $m.Add_Click($wahl); [void]$datei.MenuItems.Add($m) }
$datei.MenuItems[2].Enabled = $false
$zoom = $leiste.MenuItems.Add('Ansicht').MenuItems.Add('Zoom')
foreach ($n in 'Gross', 'Klein') { $m = New-Object Windows.Forms.MenuItem($n); $m.Add_Click($wahl); [void]$zoom.MenuItems.Add($m) }
$form.Menu = $leiste
$feld = Neu 'Label' 'Rechtsklickfeld' 10 320 260 40 $null
$feld.BorderStyle = 'FixedSingle'
$kontext = New-Object Windows.Forms.ContextMenu
foreach ($n in 'Kopieren', 'Einfuegen') { $m = New-Object Windows.Forms.MenuItem($n); $m.Add_Click({ Setze 'Kontextwahl' $this.Text }); [void]$kontext.MenuItems.Add($m) }
$feld.ContextMenu = $kontext

# ---------------------------------------------------------------- Zeilen mit gleichnamigen Knöpfen
function Ordne($kasten) { $h = 20; foreach ($z in $kasten.Controls) { $z.Top = $h; $h += 34 } }

function NeueZeile($kasten, [string]$text, [string]$knopf, [string]$wort, [bool]$benannt) {
    $z = New-Object Windows.Forms.Panel
    $z.SetBounds(8, 20, 300, 32)
    if ($benannt) { $z.AccessibleName = $text }
    $s = New-Object Windows.Forms.Label
    $s.Text = $text
    $s.SetBounds(4, 7, 150, 20)
    $z.Controls.Add($s)
    $x = New-Object Windows.Forms.Button
    $x.Text = $knopf
    $x.Tag = @($text, $wort)
    $x.SetBounds(170, 2, 100, 27)
    $x.Add_Click({ Setze $this.Tag[1] $this.Tag[0]; $script:treffer++; Setze 'Treffer' ([string]$script:treffer) })
    $z.Controls.Add($x)
    $kasten.Controls.Add($z)
    return $z
}

$zeilen = Neu 'GroupBox' 'Zeilen' 10 410 330 300 $null
foreach ($n in 'A', 'B', 'C', 'D', 'E') { [void](NeueZeile $zeilen ('Zeile ' + $n) 'Loeschen' 'Letzte Zeile' $true) }
Ordne $zeilen
$k = Neu 'Button' 'Zeile einfuegen' 10 375 130 28 $null
$k.Add_Click({ $z = NeueZeile $script:zeilen 'Zeile Neu' 'Loeschen' 'Letzte Zeile' $true; $script:zeilen.Controls.SetChildIndex($z, 0); Ordne $script:zeilen })
$k = Neu 'Button' 'Zeile C entfernen' 150 375 140 28 $null
$k.Add_Click({ $weg = @($script:zeilen.Controls | Where-Object { $_.AccessibleName -eq 'Zeile C' }); foreach ($z in $weg) { $script:zeilen.Controls.Remove($z); $z.Dispose() }; Ordne $script:zeilen })

$posten = Neu 'Panel' '' 420 410 330 300 $null
foreach ($n in 1, 2, 3) { [void](NeueZeile $posten ('Posten ' + $n) 'Weg' 'Letzter Posten' $false) }
Ordne $posten
$k = Neu 'Button' 'Posten einfuegen' 420 375 130 28 $null
$k.Add_Click({ $z = NeueZeile $script:posten 'Posten 0' 'Weg' 'Letzter Posten' $false; $script:posten.Controls.SetChildIndex($z, 0); Ordne $script:posten })
$k = Neu 'Button' 'Nur Posten 3 lassen' 560 375 150 28 $null
$k.Add_Click({ $weg = @($script:posten.Controls | Where-Object { $_.Controls[0].Text -ne 'Posten 3' }); foreach ($z in $weg) { $script:posten.Controls.Remove($z); $z.Dispose() }; Ordne $script:posten })

[Windows.Forms.Application]::Run($form)
