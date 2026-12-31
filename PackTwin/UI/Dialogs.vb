Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

Public Class DialogBase
    Inherits Form
    Protected ReadOnly Body As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 1, .Padding = New Padding(18, 16, 18, 14), .Dock = DockStyle.Fill}
    Protected ReadOnly Buttons As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.RightToLeft, .Dock = DockStyle.Fill, .Margin = New Padding(0, 14, 0, 0), .WrapContents = False}
    Protected Sub New(title As String)
        Text = title
        AutoScaleDimensions = New SizeF(96, 96) : AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 9.75F)
        FormBorderStyle = FormBorderStyle.FixedDialog : MaximizeBox = False : MinimizeBox = False : ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent : BackColor = Theme.Card : ForeColor = Theme.Ink
        AutoSize = True : AutoSizeMode = AutoSizeMode.GrowAndShrink
        Controls.Add(Body)
    End Sub
    Protected Function AddText(t As String, Optional c As Color? = Nothing) As Label
        Dim l As New Label With {.Text = t, .AutoSize = True, .MaximumSize = New Size(460, 0), .Margin = New Padding(0, 0, 0, 10), .ForeColor = If(c, Theme.Ink), .UseMnemonic = False}
        Body.Controls.Add(l)
        Return l
    End Function
    Protected Sub Finish(ok As String, cancel As String)
        Dim o = Theme.MakeButton(ok, True), c = Theme.MakeButton(cancel)
        o.DialogResult = DialogResult.OK : c.DialogResult = DialogResult.Cancel
        Buttons.Controls.Add(o) : Buttons.Controls.Add(c)
        Body.Controls.Add(Buttons)
        AcceptButton = o : CancelButton = c
    End Sub
End Class

Public Class PasswordDialog
    Inherits DialogBase
    Private ReadOnly _box As New TextBox With {.UseSystemPasswordChar = True, .Width = 360, .MaxLength = 127, .Margin = New Padding(0, 0, 0, 6)}
    Public ReadOnly Property Password As String
        Get
            Return _box.Text
        End Get
    End Property
    Public Sub New(wrong As Boolean, Optional file As String = "")
        MyBase.New(T("Κωδικός ¤", "¤ password"))
        If file <> "" Then AddText(file)
        AddText(If(wrong, T("Ο κωδικός δεν ταιριάζει. Γράψε τον ξανά.", "The password doesn't match. Type it again."), T("Το ¤ είναι κλειδωμένο με κωδικό.", "The ¤ is protected with a password.")), If(wrong, Theme.Red, Theme.Ink))
        Body.Controls.Add(_box)
        Dim show As New CheckBox With {.Text = T("Να φαίνεται", "Show it"), .AutoSize = True}
        AddHandler show.CheckedChanged, Sub() _box.UseSystemPasswordChar = Not show.Checked
        Body.Controls.Add(show)
        Finish("OK", T("Άκυρο", "Cancel"))
        ActiveControl = _box
    End Sub
End Class

Public Class ConfirmDialog
    Inherits DialogBase
    Public Sub New(title As String, lines As IEnumerable(Of (Text As String, Warn As Boolean)), ok As String)
        MyBase.New(title)
        For Each l In lines : AddText(l.Text, If(l.Warn, Theme.Red, Theme.Ink)) : Next
        Finish(ok, T("Άκυρο", "Cancel"))
        ActiveControl = Buttons.Controls(1)
    End Sub
End Class

''' <summary>Choice of level for packing the whole archive again.</summary>
Public Class RecompressDialog
    Inherits DialogBase
    Private ReadOnly _box As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 260, .Margin = New Padding(0, 0, 0, 12)}
    Public ReadOnly Property Level As Integer
        Get
            Return _box.SelectedIndex
        End Get
    End Property
    Public Sub New(names As IEnumerable(Of String), start As Integer, size As Long, file As String, timeText As Func(Of Integer, String), warnBin As Boolean)
        MyBase.New(T("Συμπίεση όλων από την αρχή", "Compress everything again"))
        AddText(file & "  (" & Fmt.Size(size) & ")")
        AddText(T("Όλα τα αρχεία μέσα στο ¤ θα αποσυμπιεστούν και θα συμπιεστούν ξανά με αυτό το επίπεδο:", "All files in the ¤ will be unpacked and compressed again with this level:"))
        For Each n In names : _box.Items.Add(n) : Next
        Body.Controls.Add(_box)
        Dim time1 = AddText("")
        AddHandler _box.SelectedIndexChanged, Sub() time1.Text = timeText(_box.SelectedIndex)
        _box.SelectedIndex = start
        AddText(If(warnBin, T("Αυτός ο δίσκος ίσως δεν έχει Κάδο Ανακύκλωσης: το σημερινό ¤ μπορεί να χαθεί οριστικά.", "This drive may have no Recycle Bin: the current ¤ can be lost for good."),
                   T("Το σημερινό ¤ θα πάει στον Κάδο Ανακύκλωσης, μόνο αν το νέο βγει σωστό.", "The current ¤ goes to the Recycle Bin, only if the new one is correct.")), If(warnBin, Theme.Red, Theme.Ink))
        Finish(T("Έναρξη", "Start"), T("Άκυρο", "Cancel"))
        ActiveControl = _box
    End Sub
End Class

Public Class SettingsDialog
    Inherits DialogBase
    Private ReadOnly _lang As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 200, .Margin = New Padding(0, 0, 0, 14)}
    Private ReadOnly _exe As New TextBox With {.Width = 380}
    Private ReadOnly _test As New CheckBox With {.AutoSize = True}
    Private ReadOnly _news As New CheckBox With {.AutoSize = True}
    Private ReadOnly _deep As New CheckBox With {.AutoSize = True}
    Public Property CheckNow As Boolean
    Private ReadOnly _s As Settings

    Public Sub New(s As Settings, foundExe As String)
        MyBase.New(T("Ρυθμίσεις", "Settings"))
        _s = s
        AddText(T("Γλώσσα", "Language"))
        _lang.Items.AddRange({"Ελληνικά", "English"}) : _lang.SelectedIndex = If(Lang.Greek, 0, 1)
        Body.Controls.Add(_lang)
        AddText(T("Το Rar.exe του WinRAR (κενό = αυτόματα)", "WinRAR's Rar.exe (empty = automatic)"))
        Dim row As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 0, 0, 14)}
        _exe.Text = foundExe : _exe.Anchor = AnchorStyles.Left
        Dim b = Theme.MakeButton(T("Επιλογή…", "Browse…"))
        AddHandler b.Click, Sub()
                                Using d As New OpenFileDialog With {.Filter = "Rar.exe|Rar.exe"}
                                    If d.ShowDialog(Me) = DialogResult.OK Then _exe.Text = d.FileName
                                End Using
                            End Sub
        row.Controls.Add(_exe) : row.Controls.Add(b) : Body.Controls.Add(row)
        _test.Text = T("Δοκιμή ολόκληρου του συμπιεσμένου σε κάθε συγχρονισμό, όχι μόνο των νέων αρχείων (πιο αργό)", "Test the whole archive at every synchronization, not only the new files (slower)")
        _test.Checked = s.TestAll
        Body.Controls.Add(_test)
        _deep.Text = T("Σύγκριση και των περιεχομένων, όχι μόνο μεγέθους και ημερομηνίας (πιο αργό)", "Compare the contents too, not only size and date (slower)")
        _deep.Checked = s.CheckContents
        Body.Controls.Add(_deep)
        _news.Text = T("Έλεγχος για νέα έκδοση στην αρχή", "Look for a new version at the start")
        _news.Checked = s.CheckUpdates
        Body.Controls.Add(_news)
        Dim ver As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 12, 0, 0)}
        ver.Controls.Add(New Label With {.Text = T("Έκδοση ", "Version ") & Updater.Current().ToString(3), .AutoSize = True, .ForeColor = Theme.Muted, .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 0, 8, 0)})
        Dim now = Theme.MakeButton(T("Έλεγχος τώρα", "Check now"))
        AddHandler now.Click, Sub()
                                  CheckNow = True
                                  DialogResult = DialogResult.OK
                                  Close()
                              End Sub
        ver.Controls.Add(now)
        Body.Controls.Add(ver)
        Finish(T("Αποθήκευση", "Save"), T("Άκυρο", "Cancel"))
    End Sub

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If DialogResult = DialogResult.OK Then
            If _exe.Text.Trim() <> "" AndAlso Not File.Exists(_exe.Text.Trim()) Then
                MessageBox.Show(Me, T("Αυτό το Rar.exe δεν υπάρχει.", "This Rar.exe does not exist."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning)
                e.Cancel = True
            Else
                _s.Language = If(_lang.SelectedIndex = 0, "el", "en")
                _s.RarExe = _exe.Text.Trim()
                _s.TestAll = _test.Checked
                _s.CheckUpdates = _news.Checked
                _s.CheckContents = _deep.Checked
                _s.Save()
            End If
        End If
        MyBase.OnFormClosing(e)
    End Sub
End Class
