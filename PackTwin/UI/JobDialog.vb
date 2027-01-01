Imports System.IO
Imports System.Windows.Forms

''' <summary>Folder and archive of one line.</summary>
Public Class JobDialog
    Inherits DialogBase
    Private ReadOnly _folder As New TextBox With {.Width = 420}
    Private ReadOnly _archive As New TextBox With {.Width = 420}
    Private ReadOnly _way As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 420, .Margin = New Padding(3, 0, 0, 10)}
    Private ReadOnly _delete As New CheckBox With {.AutoSize = True}
    Private ReadOnly _level As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 420, .Margin = New Padding(3, 0, 0, 10)}
    Private ReadOnly _place As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 420, .Margin = New Padding(3, 0, 0, 10)}
    Private ReadOnly _job As Job

    Public Shared ReadOnly Property ArchiveFilter As String
        Get
            Return "RAR, ZIP, 7z, OMNI|*.rar;*.zip;*.7z;*.omni;*.cbr;*.cbz;*.cb7;*.7z.001;*.zip.001|" & T("Όλα", "All") & "|*.*"
        End Get
    End Property

    Public Shared Function LevelName(n As Integer) As String
        Return If(Lang.Greek, {"Χωρίς συμπίεση", "Πολύ γρήγορη", "Γρήγορη", "Κανονική", "Καλή", "Μέγιστη"}, {"No compression", "Fastest", "Fast", "Normal", "Good", "Best"})(n)
    End Function

    Public Sub New(j As Job, isNew As Boolean)
        MyBase.New(If(isNew, T("Προσθήκη στη λίστα", "Add to the list"), T("Αλλαγή", "Edit")))
        _job = j
        _folder.Text = j.Folder : _archive.Text = j.Archive
        AddText(T("Φάκελος", "Folder")).Margin = New Padding(0, 0, 0, 2)
        Body.Controls.Add(Row(_folder, Sub()
                                           Using d As New FolderBrowserDialog With {.UseDescriptionForTitle = True, .Description = T("Διάλεξε φάκελο", "Choose a folder")}
                                               If Directory.Exists(_folder.Text) Then d.SelectedPath = _folder.Text
                                               If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                               _folder.Text = d.SelectedPath
                                               If _archive.Text = "" Then _archive.Text = Job.FromFolder(d.SelectedPath).Archive
                                           End Using
                                       End Sub))
        AddText(T("Συμπιεσμένο αρχείο (αν δεν υπάρχει, θα δημιουργηθεί)", "Archive (made if it doesn't exist)")).Margin = New Padding(0, 0, 0, 2)
        Body.Controls.Add(Row(_archive, Sub()
                                            Using d As New OpenFileDialog With {.CheckFileExists = False, .DefaultExt = "zip", .Filter = ArchiveFilter}
                                                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                                _archive.Text = d.FileName
                                                If _folder.Text = "" Then _folder.Text = Job.FromArchive(d.FileName).Folder
                                            End Using
                                        End Sub))
        _way.Items.AddRange({T("Από τον φάκελο προς το συμπιεσμένο", "From the folder to the archive"), T("Από το συμπιεσμένο προς τον φάκελο", "From the archive to the folder")})
        AddHandler _way.SelectedIndexChanged, Sub() _delete.Text = If(_way.SelectedIndex = 0, T("Διαγραφή από το συμπιεσμένο όσων δεν υπάρχουν στον φάκελο", "Delete from the archive what is not in the folder"),
                                                                      T("Διαγραφή από τον φάκελο όσων δεν υπάρχουν στο συμπιεσμένο", "Delete from the folder what is not in the archive"))
        _way.SelectedIndex = If(j.ToArchive, 0, 1)
        Body.Controls.Add(_way)
        _delete.Checked = j.DeleteExtra
        Body.Controls.Add(_delete)
        AddText(T("Συμπίεση για όσα μπουν", "Compression for new files")).Margin = New Padding(0, 10, 0, 2)
        _level.Items.Add(T("Αυτόματα, όπως το συμπιεσμένο", "Automatic, like the archive"))
        For n = 0 To 5 : _level.Items.Add(LevelName(n)) : Next
        _level.SelectedIndex = Math.Clamp(j.Level + 1, 0, 6)
        Body.Controls.Add(_level)
        AddText(T("Θέση μέσα στο συμπιεσμένο", "Place inside the archive")).Margin = New Padding(0, 0, 0, 2)
        _place.Items.Add(T("Αυτόματα", "Automatic")) : _place.Items.Add(T("(αρχή του αρχείου)", "(top of the archive)"))
        For Each t1 In If(j.Result Is Nothing, New List(Of String), Engine.TopFolders(j.Result.Archive)) : _place.Items.Add(t1) : Next
        If j.Place <> "" AndAlso Not _place.Items.Contains(j.Place) Then _place.Items.Add(j.Place)
        _place.SelectedIndex = If(j.Place Is Nothing, 0, If(j.Place = "", 1, _place.Items.IndexOf(j.Place)))
        Body.Controls.Add(_place)
        Finish("OK", T("Άκυρο", "Cancel"))
    End Sub

    Private Shared Function Row(box As TextBox, pick As Action) As Control
        Dim r As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0, 0, 0, 8)}, b = Theme.MakeButton(T("Επιλογή…", "Browse…"))
        box.Anchor = AnchorStyles.Left
        AddHandler b.Click, Sub() pick()
        r.Controls.Add(box) : r.Controls.Add(b)
        Return r
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If DialogResult = DialogResult.OK Then
            Dim t1 As New Job With {.Folder = _folder.Text.Trim().Trim(""""c), .Archive = _archive.Text.Trim().Trim(""""c), .ToArchive = _way.SelectedIndex = 0}
            Dim wrong = t1.Problem()
            If wrong <> "" Then
                MessageBox.Show(Me, wrong & ".", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning)
                e.Cancel = True
            Else
                _job.Folder = t1.Folder : _job.Archive = t1.Archive : _job.ToArchive = t1.ToArchive : _job.DeleteExtra = _delete.Checked
                _job.Level = _level.SelectedIndex - 1
                _job.Place = If(_place.SelectedIndex = 0, Nothing, If(_place.SelectedIndex = 1, "", CStr(_place.SelectedItem)))
                _job.Reset()
            End If
        End If
        MyBase.OnFormClosing(e)
    End Sub
End Class
