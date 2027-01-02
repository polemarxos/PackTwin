Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Above: the list of folders with their archives. Below: the files that will change in the chosen lines.</summary>
Public Class MainForm
    Inherits Form

    Private ReadOnly _s As Settings, _runner As JobRunner, _engine As Engine, _store As ToolStore, _book As SpeedBook
    Private _rarTool As RarTool, _omniTool As OmniTool
    Private _cts As CancellationTokenSource, _last As ProgressInfo, _lastAt As Long, _start As Long, _filling As Boolean
    Private WithEvents _clock As New System.Windows.Forms.Timer With {.Interval = 500}
    Private _shown As New List(Of (Job As Job, Item As CompareItem))

    Private ReadOnly _jobs As New SmoothGrid, _files As New SmoothGrid
    Private ReadOnly _split As New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .Margin = New Padding(0, 4, 0, 6), .SplitterWidth = 8}
    Private ReadOnly _add As Button, _many As Button, _edit As Button, _remove As Button, _again As Button, _settings As Button
    Private ReadOnly _compare As Button, _sync As Button, _test As Button, _stop As Button, _all As Button, _none As Button
    Private ReadOnly _chips As New List(Of RadioButton)
    Private ReadOnly _title As New Label With {.AutoSize = True, .Font = New Font("Segoe UI Semibold", 11.25F), .Margin = New Padding(0, 6, 0, 2), .UseMnemonic = False}
    Private ReadOnly _status As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft, .AutoEllipsis = True, .UseMnemonic = False}
    Private ReadOnly _bar As New ThinBar With {.Dock = DockStyle.Fill, .Visible = False, .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly _noJobs As Label, _noFiles As Label

    Public Property RestartWanted As Boolean

    Public Sub New(s As Settings, Optional folder As String = "", Optional archive As String = "")
        _s = s
        _store = ToolStore.Locate(AppContext.BaseDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackTwin"))
        _book = New SpeedBook(s.Learned)
        OmniEngine.Speeds = s.OmniSpeeds
        AddHandler OmniEngine.SpeedsChanged, Sub() s.OmniSpeeds = OmniEngine.Speeds ' saved with the rest after each job
        _engine = New Engine(AddressOf ToolFor, AddressOf RecycleBin.Send, _book)
        _runner = New JobRunner(_engine, AddressOf AskPassword)
        ' Until 1.1 there was a window for a single pair: its last one becomes the first line.
        If s.Jobs.Count = 0 AndAlso s.Pairs.Count > 0 Then s.Jobs.Add(New Job With {.Folder = s.Pairs(0).Folder, .Archive = s.Pairs(0).Rar, .Level = s.Pairs(0).Level, .ToArchive = s.ToRar})
        For Each j In s.Jobs.Where(Function(x) x.Level < 0)
            j.Level = If(s.Pairs.FirstOrDefault(Function(p) p.Folder.Equals(j.Folder, StringComparison.OrdinalIgnoreCase) AndAlso p.Rar.Equals(j.Archive, StringComparison.OrdinalIgnoreCase))?.Level, -1)
        Next
        s.Pairs.Clear()

        SuspendLayout()
        AutoScaleDimensions = New SizeF(96, 96) : AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 9.75F)
        Text = "PackTwin" : BackColor = Theme.Back : ForeColor = Theme.Ink
        ClientSize = New Size(1100, 740) : MinimumSize = New Size(980, 600) : StartPosition = FormStartPosition.CenterScreen
        Using st = GetType(MainForm).Assembly.GetManifestResourceStream("app.ico") : Icon = New Icon(st) : End Using
        AllowDrop = True

        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(14, 10, 14, 10), .ColumnCount = 1, .RowCount = 4}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 18)) : root.RowStyles.Add(New RowStyle(SizeType.AutoSize))

        ' --- buttons
        Dim top As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .Margin = New Padding(0)}
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : top.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim left1 As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        _add = Theme.MakeButton(T("Προσθήκη…", "Add…")) : _many = Theme.MakeButton(T("Πολλά αρχεία…", "Several archives…"))
        _edit = Theme.MakeButton(T("Αλλαγή…", "Edit…")) : _remove = Theme.MakeButton(T("Αφαίρεση", "Remove"))
        _again = Theme.MakeButton(T("Συμπίεση όλων από την αρχή…", "Compress everything again…")) : _settings = Theme.MakeButton(T("Ρυθμίσεις", "Settings"))
        For Each b In {_add, _many, _edit, _remove, _again} : left1.Controls.Add(b) : Next
        _add.Margin = New Padding(0, 4, 4, 4)
        top.Controls.Add(left1, 0, 0) : top.Controls.Add(_settings, 1, 0)
        root.Controls.Add(top, 0, 0)

        ' --- the list
        BuildJobs()
        _noJobs = MakeNote(T("Φτιάξε τη λίστα σου: πρόσθεσε έναν φάκελο με το συμπιεσμένο του," & vbCrLf & "ή σύρε εδώ όσους φακέλους και αρχεία θέλεις.", "Make your list: add a folder with its archive," & vbCrLf & "or drag as many folders and archives here as you like."))
        _split.Panel1.Controls.Add(Frame(_jobs, _noJobs))

        ' --- the files
        Dim low As New TableLayoutPanel With {.Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Margin = New Padding(0)}
        low.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        low.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : low.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : low.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        low.Controls.Add(_title, 0, 0)
        Dim fr As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .Margin = New Padding(0, 0, 0, 4)}
        fr.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : fr.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim chips As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        For i = 0 To 5
            Dim c = Theme.MakeToggle("") : _chips.Add(c) : chips.Controls.Add(c)
            AddHandler c.CheckedChanged, Sub(o, e) If DirectCast(o, RadioButton).Checked Then ShowFiles()
        Next
        Dim ticks As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        _all = Theme.MakeButton(T("Όλα", "Tick all")) : _none = Theme.MakeButton(T("Κανένα", "None"))
        ticks.Controls.Add(_all) : ticks.Controls.Add(_none)
        fr.Controls.Add(chips, 0, 0) : fr.Controls.Add(ticks, 1, 0)
        low.Controls.Add(fr, 0, 1)
        BuildFiles()
        _noFiles = MakeNote("")
        low.Controls.Add(Frame(_files, _noFiles), 0, 2)
        _split.Panel2.Controls.Add(low)
        root.Controls.Add(_split, 0, 1)
        root.Controls.Add(_bar, 0, 2)

        ' --- bottom
        Dim foot As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 5, .Margin = New Padding(0)}
        foot.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For i = 1 To 4 : foot.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : Next
        _stop = Theme.MakeButton(T("Διακοπή", "Stop")) : _stop.Visible = False
        _compare = Theme.MakeButton(T("1. Σύγκριση", "1. Compare"), True) : _compare.Padding = New Padding(16, 6, 16, 6)
        _sync = Theme.MakeButton(T("2. Συγχρονισμός", "2. Synchronize"), True) : _sync.Padding = New Padding(16, 6, 16, 6)
        _test = Theme.MakeButton(T("3. Δοκιμή", "3. Test"), True) : _test.Padding = New Padding(16, 6, 16, 6)
        Dim tip As New ToolTip()
        tip.SetToolTip(_test, T("Διαβάζει όλα τα αρχεία μέσα στα τσεκαρισμένα συμπιεσμένα και ελέγχει ότι δεν είναι χαλασμένα. Δεν αλλάζει τίποτα.", "Reads every file inside the ticked archives and checks that they are not damaged. Changes nothing."))
        foot.Controls.Add(_status, 0, 0) : foot.Controls.Add(_stop, 1, 0) : foot.Controls.Add(_compare, 2, 0) : foot.Controls.Add(_sync, 3, 0) : foot.Controls.Add(_test, 4, 0)
        root.Controls.Add(foot, 0, 3)
        Controls.Add(root)
        ResumeLayout(True)
        _split.SplitterDistance = CInt(_split.Height * 0.34)
        _split.Panel1MinSize = 110 : _split.Panel2MinSize = 160 ' only now: before the layout there is no room for them

        AddHandler _add.Click, Async Sub()
                                   Dim j As New Job
                                   Using d As New JobDialog(j, True)
                                       If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                   End Using
                                   Await AddJobs({j})
                               End Sub
        AddHandler _many.Click, Async Sub()
                                    Dim names As String()
                                    Using d As New OpenFileDialog With {.Multiselect = True, .Filter = JobDialog.ArchiveFilter, .Title = T("Διάλεξε όσα αρχεία θέλεις", "Choose as many archives as you like")}
                                        If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                        names = d.FileNames
                                    End Using
                                    Await AddJobs(names.Select(Function(f) Job.FromArchive(f)))
                                End Sub
        AddHandler _edit.Click, Async Sub() Await EditJob()
        AddHandler _remove.Click, Sub()
                                      For Each j In Selected() : _s.Jobs.Remove(j) : Next
                                      Changed()
                                  End Sub
        AddHandler _again.Click, Async Sub() Await RecompressNow()
        AddHandler _settings.Click, AddressOf OpenSettings
        AddHandler _compare.Click, Async Sub() Await CompareJobs(Ticked())
        AddHandler _sync.Click, Async Sub() Await SyncAll(True)
        AddHandler _test.Click, Async Sub() Await TestJobs()
        AddHandler _stop.Click, Sub()
                                    _cts?.Cancel()
                                    _stop.Enabled = False
                                End Sub
        AddHandler _all.Click, Sub() TickFiles(_shown, True)
        AddHandler _none.Click, Sub() TickFiles(_shown, False)
        If folder <> "" OrElse archive <> "" Then
            Dim j = If(archive = "", Job.FromFolder(folder), Job.FromArchive(archive))
            If folder <> "" Then j.Folder = folder
            If Not _s.Jobs.Any(Function(x) SamePaths(x, j)) Then _s.Jobs.Add(j)
        End If
        _chips(0).Checked = True
        Fill()
    End Sub

    Private Shared Function MakeNote(text As String) As Label
        Return New Label With {.Text = text, .Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Theme.Muted, .BackColor = Theme.Card, .UseMnemonic = False}
    End Function

    Private Shared Function Frame(grid As Control, note As Control) As Panel
        Dim p As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0), .BackColor = Theme.Line, .Padding = New Padding(1)}
        p.Controls.Add(grid) : p.Controls.Add(note) : note.BringToFront()
        Return p
    End Function

    ' ------------------------------------------------------------ the list

    Private Sub BuildJobs()
        Theme.StyleGrid(_jobs)
        Dim fix = DataGridViewAutoSizeColumnMode.None
        _jobs.Columns.Add(New DataGridViewCheckBoxColumn With {.Width = 34, .AutoSizeMode = fix, .Resizable = DataGridViewTriState.False})
        _jobs.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Φάκελος", "Folder"), .FillWeight = 30})
        _jobs.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = "", .Width = 44, .AutoSizeMode = fix, .Resizable = DataGridViewTriState.False, .ToolTipText = T("Κλικ στο βέλος για να αλλάξει η κατεύθυνση", "Click the arrow to change the direction"),
                          .DefaultCellStyle = New DataGridViewCellStyle With {.Alignment = DataGridViewContentAlignment.MiddleCenter, .Padding = New Padding(0), .Font = New Font("Segoe UI", 12.0F, FontStyle.Bold)}})
        _jobs.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Συμπιεσμένο", "Archive"), .FillWeight = 30})
        _jobs.Columns.Add(New DataGridViewCheckBoxColumn With {.HeaderText = T("Διαγραφές", "Deletions"), .Width = 88, .AutoSizeMode = fix, .ToolTipText = T("Διαγραφή όσων δεν υπάρχουν στην άλλη πλευρά", "Delete what is not on the other side")})
        _jobs.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Κατάσταση", "Status"), .FillWeight = 36})
        For Each c As DataGridViewColumn In _jobs.Columns : c.SortMode = DataGridViewColumnSortMode.NotSortable : Next
        AddHandler _jobs.CellValueNeeded, Sub(o, e)
                                              If e.RowIndex >= _s.Jobs.Count Then Return
                                              Dim j = _s.Jobs(e.RowIndex)
                                              Select Case e.ColumnIndex
                                                  Case 0 : e.Value = j.Checked
                                                  Case 1 : e.Value = If(j.Folder = "", T("(διάλεξε φάκελο)", "(choose a folder)"), Shown(j.Folder))
                                                  Case 2 : e.Value = If(j.ToArchive, "→", "←")
                                                  Case 3 : e.Value = If(j.Archive = "", T("(διάλεξε αρχείο)", "(choose an archive)"), Shown(j.Archive))
                                                  Case 4 : e.Value = j.DeleteExtra
                                                  Case 5
                                                      e.Value = If(j.Status = JobStatus.Fresh, T("Θέλει σύγκριση", "Needs comparing"), j.Message)
                                                      If j.Tested <> "" Then e.Value = j.Tested & "  ·  " & CStr(e.Value)
                                              End Select
                                          End Sub
        AddHandler _jobs.CellFormatting, Sub(o, e)
                                             If e.RowIndex < 0 OrElse e.RowIndex >= _s.Jobs.Count Then Return
                                             Dim j = _s.Jobs(e.RowIndex), c = If(j.Checked, Theme.Ink, Theme.Muted)
                                             If e.ColumnIndex = 5 Then
                                                 Select Case j.Status
                                                     Case JobStatus.Failed, JobStatus.Partly : c = Theme.Red
                                                     Case JobStatus.Todo : c = If(j.Plan.Deletes + j.Plan.Older > 0, Theme.Red, Theme.Blue)
                                                     Case JobStatus.Done, JobStatus.Same : c = Theme.Teal
                                                     Case Else : c = Theme.Muted
                                                 End Select
                                             End If
                                             e.CellStyle.ForeColor = c : e.CellStyle.SelectionForeColor = c
                                         End Sub
        AddHandler _jobs.CellToolTipTextNeeded, Sub(o, e)
                                                    If e.RowIndex < 0 OrElse e.RowIndex >= _s.Jobs.Count Then Return
                                                    Dim j = _s.Jobs(e.RowIndex)
                                                    If e.ColumnIndex = 1 Then e.ToolTipText = j.Folder
                                                    If e.ColumnIndex = 3 Then e.ToolTipText = j.Archive
                                                    If e.ColumnIndex = 5 Then e.ToolTipText = String.Join(vbCrLf, {j.Message, j.Tested}.Where(Function(x) x <> ""))
                                                End Sub
        AddHandler _jobs.CellClick, Async Sub(o, e)
                                        If e.RowIndex < 0 OrElse e.RowIndex >= _s.Jobs.Count OrElse _cts IsNot Nothing Then Return
                                        Dim j = _s.Jobs(e.RowIndex)
                                        Select Case e.ColumnIndex
                                            Case 0
                                                j.Checked = Not j.Checked
                                                Changed()
                                            Case 2, 4
                                                If e.ColumnIndex = 2 Then
                                                    j.ToArchive = Not j.ToArchive : j.DeleteExtra = False ' ticked for one side must not count for the other
                                                Else
                                                    j.DeleteExtra = Not j.DeleteExtra
                                                End If
                                                j.Reset() : Changed()
                                                Await CompareJobs({j})
                                        End Select
                                    End Sub
        AddHandler _jobs.CellDoubleClick, Async Sub(o, e) If e.RowIndex >= 0 AndAlso {1, 3, 5}.Contains(e.ColumnIndex) Then Await EditJob()
        AddHandler _jobs.SelectionChanged, Sub() If Not _filling Then ShowFiles()
        AddHandler _jobs.KeyDown, Async Sub(o, e)
                                      If _cts IsNot Nothing Then Return
                                      If e.KeyCode = Keys.Delete Then _remove.PerformClick() : e.Handled = True
                                      If e.KeyCode = Keys.Enter Then e.Handled = True : Await EditJob()
                                  End Sub
    End Sub

    ''' <summary>The name first: in a narrow column the end of a long path would be cut off.</summary>
    Private Shared Function Shown(file As String) As String
        Dim name1 = Path.GetFileName(file)
        Return If(name1 = "", file, name1 & "   (" & Path.GetDirectoryName(file) & ")")
    End Function

    Private Shared Function SamePaths(a As Job, b As Job) As Boolean
        Return a.Folder.Equals(b.Folder, StringComparison.OrdinalIgnoreCase) AndAlso a.Archive.Equals(b.Archive, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Function Ticked() As List(Of Job)
        Return _s.Jobs.Where(Function(j) j.Checked).ToList()
    End Function

    Private Function Selected() As List(Of Job)
        Return _jobs.SelectedRows.Cast(Of DataGridViewRow).Select(Function(r) r.Index).Where(Function(i) i < _s.Jobs.Count).OrderBy(Function(i) i).Select(Function(i) _s.Jobs(i)).ToList()
    End Function

    Private Sub SelectJobs(jobs As IEnumerable(Of Job))
        _filling = True
        _jobs.ClearSelection()
        For Each j In jobs
            Dim i = _s.Jobs.IndexOf(j)
            If i >= 0 AndAlso i < _jobs.RowCount Then _jobs.Rows(i).Selected = True
        Next
        _filling = False
        ShowFiles()
    End Sub

    Private Async Function EditJob() As Task
        Dim j = Selected().FirstOrDefault()
        If j Is Nothing OrElse _cts IsNot Nothing Then Return
        Using d As New JobDialog(j, False)
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
        End Using
        Changed()
        Await CompareJobs({j})
    End Function

    ''' <summary>New lines are compared at once, so their files show without another click.</summary>
    Private Async Function AddJobs(jobs As IEnumerable(Of Job)) As Task
        Dim fresh As New List(Of Job)
        For Each j In jobs
            If _s.Jobs.Any(Function(x) SamePaths(x, j)) Then Continue For
            _s.Jobs.Add(j) : fresh.Add(j)
        Next
        Changed()
        If fresh.Count > 0 Then Await CompareJobs(fresh)
    End Function

    Private Sub Changed()
        _s.Save()
        Fill()
    End Sub

    Private Sub Fill()
        If _jobs.RowCount <> _s.Jobs.Count Then
            _filling = True
            _jobs.RowCount = 0 : _jobs.RowCount = _s.Jobs.Count
            _filling = False
        End If
        _jobs.Invalidate()
        _noJobs.Visible = _s.Jobs.Count = 0
        ShowFiles()
    End Sub

    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If _cts Is Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        MyBase.OnDragEnter(e)
    End Sub
    Protected Overrides Async Sub OnDragDrop(e As DragEventArgs)
        MyBase.OnDragDrop(e)
        If _cts IsNot Nothing Then Return
        Dim all = If(TryCast(e.Data.GetData(DataFormats.FileDrop), String()), {})
        ' Photos and Photos.zip dropped together are one line, not two: AddJobs leaves the second one out.
        Await AddJobs(all.Where(Function(f) Directory.Exists(f) OrElse ArchiveTool.KindByName(f).HasValue).Select(Function(f) If(Directory.Exists(f), Job.FromFolder(f), Job.FromArchive(f))).ToList())
    End Sub

    ' ------------------------------------------------------------ the files

    Private Sub BuildFiles()
        Theme.StyleGrid(_files)
        _files.Columns.Add(New DataGridViewCheckBoxColumn With {.Width = 34, .AutoSizeMode = DataGridViewAutoSizeColumnMode.None, .Resizable = DataGridViewTriState.False})
        For Each c In {(T("Τι θα γίνει", "What will happen"), 24), (T("Αρχείο", "File"), 36), (T("Στον φάκελο", "In the folder"), 20), (T("Στο συμπιεσμένο", "In the archive"), 20), (T("Γραμμή", "Line"), 16)}
            _files.Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = c.Item1, .FillWeight = c.Item2, .SortMode = DataGridViewColumnSortMode.NotSortable})
        Next
        AddHandler _files.CellValueNeeded, Sub(o, e)
                                               If e.RowIndex >= _shown.Count Then Return
                                               Dim j = _shown(e.RowIndex).Job, i = _shown(e.RowIndex).Item
                                               Select Case e.ColumnIndex
                                                   Case 0 : e.Value = i.Checked AndAlso i.ActionFor(j.Dir, j.DeleteExtra) <> Act.None
                                                   Case 1 : e.Value = ActionText(j, i)
                                                   Case 2 : e.Value = i.Rel & If(i.IsDir, "\", "")
                                                   Case 3 : e.Value = Describe(i.InFolder, i)
                                                   Case 4 : e.Value = Describe(i.InRar, i)
                                                   Case 5 : e.Value = Path.GetFileName(j.Archive)
                                               End Select
                                           End Sub
        AddHandler _files.CellFormatting, Sub(o, e)
                                              If e.RowIndex < 0 OrElse e.RowIndex >= _shown.Count Then Return
                                              Dim j = _shown(e.RowIndex).Job, i = _shown(e.RowIndex).Item, a = i.ActionFor(j.Dir, j.DeleteExtra), c = Theme.Ink
                                              If a = Act.None OrElse Not i.Checked Then
                                                  c = Theme.Muted
                                              ElseIf e.ColumnIndex = 1 Then
                                                  c = If(a = Act.Delete OrElse i.OverwritesNewer(j.Dir), Theme.Red, If(a = Act.Add, Theme.Teal, Theme.Blue))
                                              End If
                                              e.CellStyle.ForeColor = c : e.CellStyle.SelectionForeColor = c
                                          End Sub
        AddHandler _files.CellToolTipTextNeeded, Sub(o, e) If e.RowIndex >= 0 AndAlso e.RowIndex < _shown.Count AndAlso e.ColumnIndex = 2 Then e.ToolTipText = _shown(e.RowIndex).Item.Rel
        AddHandler _files.CellClick, Sub(o, e) If e.RowIndex >= 0 AndAlso e.ColumnIndex = 0 AndAlso e.RowIndex < _shown.Count Then TickFiles({_shown(e.RowIndex)}, Not _shown(e.RowIndex).Item.Checked)
        AddHandler _files.KeyDown, Sub(o, e)
                                       If e.KeyCode <> Keys.Space Then Return
                                       Dim rows = _files.SelectedRows.Cast(Of DataGridViewRow).Where(Function(r) r.Index < _shown.Count).Select(Function(r) _shown(r.Index)).ToList()
                                       If rows.Count > 0 Then TickFiles(rows, Not rows(0).Item.Checked)
                                       e.Handled = True
                                   End Sub
    End Sub

    Private Shared Function Describe(x As Entry, i As CompareItem) As String
        If x Is Nothing Then Return If(i.IsDir AndAlso i.State = ItemState.Same, T("φάκελος", "folder"), "—")
        If x.IsDir Then Return T("φάκελος", "folder")
        Return Fmt.Size(x.Size) & "  ·  " & If(x.TimeUtc.Year < 1970, "?", x.TimeUtc.ToLocalTime().ToString(If(Lang.Greek, "dd/MM/yyyy HH:mm", "yyyy-MM-dd HH:mm"), Globalization.CultureInfo.InvariantCulture))
    End Function

    Private Shared Function ActionText(j As Job, i As CompareItem) As String
        If i.State = ItemState.Same Then Return T("Ίδιο", "Same")
        If i.State = ItemState.Conflict Then Return T("Δεν πειράζεται (δεν ταιριάζει)", "Left alone (doesn't match)")
        Dim a = i.ActionFor(j.Dir, j.DeleteExtra), arc = j.ToArchive
        If a = Act.None Then Return T("Μένει ως έχει", "Stays as it is")
        If Not i.Checked Then Return T("Παραλείπεται", "Skipped")
        Select Case a
            Case Act.Add : Return If(arc, T("Προσθήκη στο συμπιεσμένο", "Add to the archive"), T("Προσθήκη στον φάκελο", "Add to the folder"))
            Case Act.Delete : Return If(arc, T("Διαγραφή από το συμπιεσμένο", "Delete from the archive"), T("Διαγραφή από τον φάκελο", "Delete from the folder"))
            Case Else
                If i.OverwritesNewer(j.Dir) Then Return T("Αντικατάσταση με ΠΑΛΙΟΤΕΡΟ", "Replace with an OLDER one")
                Return If(arc, T("Ενημέρωση στο συμπιεσμένο", "Update in the archive"), T("Ενημέρωση στον φάκελο", "Update in the folder"))
        End Select
    End Function

    Private Shared Function Matches(j As Job, i As CompareItem, chip As Integer) As Boolean
        Dim a = i.ActionFor(j.Dir, j.DeleteExtra)
        Select Case chip
            Case 0 : Return a <> Act.None
            Case 1 : Return a = Act.Add
            Case 2 : Return a = Act.Replace
            Case 3 : Return a = Act.Delete
            Case 4 : Return a = Act.None AndAlso i.State <> ItemState.Same
            Case Else : Return i.State = ItemState.Same
        End Select
    End Function

    Private Sub ShowFiles()
        If _chips.Count < 6 OrElse _noFiles Is Nothing Then Return
        Dim lines = Selected(), ready = lines.Where(Function(j) j.Result IsNot Nothing).ToList()
        Dim every = ready.SelectMany(Function(j) j.Result.Items.Select(Function(i) (Job:=j, Item:=i))).ToList()
        Dim names = {T("Όλες οι αλλαγές", "All changes"), T("Προσθήκες", "Added"), T("Ενημερώσεις", "Updated"), T("Διαγραφές", "Deleted"), T("Μένουν", "Left as they are"), T("Ίδια", "Same")}
        For n = 0 To 5
            Dim k = n
            _chips(n).Text = names(n) & If(ready.Count = 0, "", "  " & every.Where(Function(x) Matches(x.Job, x.Item, k)).Count())
            _chips(n).Enabled = ready.Count > 0
        Next
        Dim chip = Math.Max(0, _chips.FindIndex(Function(c) c.Checked))
        _shown = every.Where(Function(x) Matches(x.Job, x.Item, chip)).ToList()
        _files.Columns(5).Visible = lines.Count > 1
        If _files.RowCount <> _shown.Count Then _files.RowCount = 0 : _files.RowCount = _shown.Count
        _files.ClearSelection() : _files.Invalidate()
        _title.Text = If(lines.Count = 1, T("Τι θα αλλάξει: ", "What will change: ") & Path.GetFileName(If(lines(0).ToArchive, lines(0).Archive, lines(0).Folder)),
                         If(lines.Count > 1, T("Τι θα αλλάξει, σε γραμμές: ", "What will change, in lines: ") & lines.Count, T("Τι θα αλλάξει", "What will change")))
        _noFiles.Visible = _shown.Count = 0
        If lines.Count = 0 Then
            _noFiles.Text = If(_s.Jobs.Count = 0, "", T("Διάλεξε μια γραμμή από τη λίστα για να δεις τα αρχεία της.", "Choose a line of the list to see its files."))
        ElseIf ready.Count = 0 Then
            _noFiles.Text = If(lines.All(Function(j) j.Status = JobStatus.Fresh), T("Πάτα «Σύγκριση» για να δεις ποια αρχεία θα αλλάξουν.", "Press ""Compare"" to see which files will change."), String.Join(vbCrLf, lines.Select(Function(j) j.Message).Where(Function(m) m <> "").Take(5)))
        ElseIf chip = 0 Then
            _noFiles.Text = T("Κανένα αρχείο δεν θα αλλάξει.", "No file will change.")
        Else
            _noFiles.Text = T("Κανένα εδώ.", "None here.")
        End If
        Buttons()
    End Sub

    Private Sub TickFiles(rows As IEnumerable(Of (Job As Job, Item As CompareItem)), value As Boolean)
        If _cts IsNot Nothing Then Return
        Dim jobs As New HashSet(Of Job)
        For Each x In rows.Where(Function(r) r.Item.ActionFor(r.Job.Dir, r.Job.DeleteExtra) <> Act.None).ToList()
            x.Item.Checked = value
            If value Then x.Job.Unticked.Remove(x.Item.Rel) Else x.Job.Unticked.Add(x.Item.Rel)
            jobs.Add(x.Job)
        Next
        For Each j In jobs : _runner.Recount(j) : Next
        _files.Invalidate() : _jobs.Invalidate() : Buttons()
    End Sub

    Private Sub Buttons()
        Dim free = _cts Is Nothing, sel = Selected(), on1 = Ticked()
        _add.Enabled = free : _many.Enabled = free : _settings.Enabled = free
        _edit.Enabled = free AndAlso sel.Count = 1 : _remove.Enabled = free AndAlso sel.Count > 0
        _again.Enabled = free AndAlso sel.Count = 1 AndAlso sel(0).Result IsNot Nothing AndAlso sel(0).Result.Archive.Exists AndAlso sel(0).Result.Archive.ReadOnlyReason = "" AndAlso sel(0).Result.Archive.Entries.Any(Function(e) Not e.IsDir)
        _all.Enabled = free AndAlso _shown.Any(Function(x) x.Item.ActionFor(x.Job.Dir, x.Job.DeleteExtra) <> Act.None) : _none.Enabled = _all.Enabled
        Dim fresh = on1.Any(Function(j) j.Status = JobStatus.Fresh), todo = on1.Where(Function(j) j.Status = JobStatus.Todo).ToList()
        _compare.Enabled = free AndAlso on1.Count > 0 : _test.Enabled = free AndAlso on1.Any(Function(j) j.Archive <> "")
        _sync.Enabled = free AndAlso todo.Count > 0 AndAlso Not fresh ' never before every ticked line has been compared
        If Not free Then Return
        Dim sum = PlanCount.Sum(todo.Select(Function(j) j.Plan))
        If fresh Then
            _status.Text = T("Πρώτα η σύγκριση, για να δεις τι θα αλλάξει.", "First compare, to see what will change.")
        ElseIf sum.Any Then
            _status.Text = T("Θα γίνουν: ", "To do: ") & sum.Text() & "  ·  " & T("χρόνος: ", "time: ") & Fmt.About(sum.Seconds) & Guessed(sum.Rough)
        Else
            _status.Text = If(on1.Count = 0, "", If(on1.All(Function(j) j.Status = JobStatus.Same OrElse j.Status = JobStatus.Done), T("Όλα εντάξει.", "Everything is up to date."), T("Δεν υπάρχει κάτι να γίνει.", "There is nothing to do.")))
        End If
    End Sub

    ' ------------------------------------------------------------ tools and settings

    Private Async Sub OpenSettings(sender As Object, e As EventArgs)
        Dim before = Lang.Greek, deep = _s.CheckContents, check = False
        Using d As New SettingsDialog(_s, WinRar.Find(_s.RarExe))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            check = d.CheckNow
        End Using
        _rarTool = Nothing
        If (_s.Language = "el") <> before Then RestartWanted = True : Close() : Return
        If _s.CheckContents <> deep Then
            For Each j In _s.Jobs : j.Reset() : Next
            Fill()
        End If
        If check Then Await LookForUpdate(True)
    End Sub

    ''' <summary>WinRAR of this computer if there is one, else the portable one in tools.</summary>
    Private Function RarPath() As String
        Dim exe = WinRar.Find(_s.RarExe)
        Return If(exe <> "", exe, If(File.Exists(_store.RarExe), _store.RarExe, ""))
    End Function

    Private Function ToolFor(kind As ArchiveKind) As ArchiveTool
        If kind = ArchiveKind.Omni Then
            If _omniTool Is Nothing Then _omniTool = New OmniTool(_store.OmniDll)
            Return _omniTool
        End If
        If kind <> ArchiveKind.Rar Then Return New SevenTool(_store.SevenExe)
        If _rarTool Is Nothing Then _rarTool = RarTool.Create(RarPath(), Path.Combine(_store.Folder, "rar-list"))
        Return _rarTool
    End Function

    ''' <summary>WinRAR is not free software, so its download is asked about once.</summary>
    Private Function RarAllowed(kind As ArchiveKind?) As Boolean
        If Not kind.HasValue OrElse kind.Value <> ArchiveKind.Rar OrElse RarPath() <> "" Then Return True
        Using d As New ConfirmDialog("WinRAR", {(T("Για αρχεία RAR χρειάζεται το πρόγραμμα του WinRAR. Θα κατέβει από το rarlab.com (4 MB) στον φάκελο tools, χωρίς εγκατάσταση.", "RAR files need WinRAR's program. It will be downloaded from rarlab.com (4 MB) to the tools folder, without installing."), False),
                                                (T("Το WinRAR είναι δοκιμαστικό: μετά από 40 ημέρες χρειάζεται άδεια. Για ZIP και 7z δεν χρειάζεται.", "WinRAR is trial software: after 40 days it needs a licence. ZIP and 7z don't need it."), False)}, T("Λήψη", "Download"))
            Return d.ShowDialog(Me) = DialogResult.OK
        End Using
    End Function

    Private Sub Warn(text As String)
        MessageBox.Show(Me, text, "PackTwin", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    ' ------------------------------------------------------------ work

    ''' <summary>Called from the working thread.</summary>
    Private Function AskPassword(j As Job, wrong As Boolean) As String
        Return CStr(Invoke(Function() As Object
                               Using d As New PasswordDialog(wrong, Path.GetFileName(j.Archive))
                                   Return If(d.ShowDialog(Me) = DialogResult.OK, d.Password, "")
                               End Using
                           End Function))
    End Function

    Private Async Function Run(work As Action(Of CancellationToken, Action(Of ProgressInfo))) As Task(Of Boolean)
        _cts = New CancellationTokenSource()
        _runner.TestAll = _s.TestAll : _runner.CheckContents = _s.CheckContents
        Dim sent = 0L, lastText = "", note = "", ok = False
        Dim ui As New Progress(Of ProgressInfo)(Sub(p)
                                                    If _cts Is Nothing Then Return
                                                    _last = p : _lastAt = Environment.TickCount64
                                                    ShowProgress()
                                                End Sub)
        _last = Nothing : _start = Environment.TickCount64 : _clock.Start()
        _bar.Visible = True : _bar.Percent = -1 : _stop.Visible = True : _stop.Enabled = True : _compare.Visible = False : _sync.Visible = False : _test.Visible = False
        Buttons()
        Try
            Await Task.Run(Sub() work(_cts.Token, Sub(p)
                                                      If p.Text = lastText AndAlso Environment.TickCount64 - sent < 80 Then Return
                                                      sent = Environment.TickCount64 : lastText = p.Text
                                                      DirectCast(ui, IProgress(Of ProgressInfo)).Report(p)
                                                  End Sub))
            ok = True
        Catch ex As OperationCanceledException
            note = T("Σταμάτησε. Όσες γραμμές γράφουν «Έγινε» έχουν τελειώσει, οι άλλες δεν άλλαξαν.", "Stopped. Lines that say ""Done"" are finished, the others were not changed.")
        Catch ex As Exception When TypeOf ex Is SyncException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
            note = ex.Message
        Finally
            _cts.Dispose() : _cts = Nothing
            _clock.Stop()
            _bar.Visible = False : _stop.Visible = False : _compare.Visible = True : _sync.Visible = True : _test.Visible = True
            _s.Save()
            Fill()
            If note <> "" Then _status.Text = note
        End Try
        Return ok
    End Function

    ''' <summary>Text, percent and time left. Runs on a timer too, so the time goes on between two reports.</summary>
    Private Sub ShowProgress() Handles _clock.Tick
        If _cts Is Nothing OrElse _last Is Nothing Then Return
        Dim t1 = _last.Text
        If _last.Percent >= 0 Then t1 &= "  " & CInt(Math.Floor(_last.Percent)) & "%"
        If _last.SecondsLeft >= 0 Then t1 &= "  ·  " & T("απομένουν ", "") & Fmt.About(Math.Max(0, _last.SecondsLeft - (Environment.TickCount64 - _lastAt) / 1000)) & T("", " left")
        Dim spent = (Environment.TickCount64 - _start) \ 1000
        If spent >= 3 Then t1 &= "  ·  " & T("πέρασαν ", "elapsed ") & Fmt.Clock(spent)
        _status.Text = t1
        _bar.Percent = _last.Percent
    End Sub

    Private Sub Repaint(j As Job)
        BeginInvoke(Sub() _jobs.Invalidate())
    End Sub

    Private Async Function CompareJobs(jobs As IReadOnlyList(Of Job)) As Task(Of Boolean)
        If _cts IsNot Nothing OrElse jobs.Count = 0 Then Return False
        Dim ok = Await RunWithTools(jobs, Sub(ct, p) _runner.Compare(jobs, ct, p, AddressOf Repaint))
        If ok Then
            _chips(0).Checked = True
            SelectJobs(jobs)
        End If
        Return ok
    End Function

    ''' <summary>Gets the programs these archives need first, if they are not there yet.</summary>
    Private Async Function RunWithTools(jobs As IReadOnlyList(Of Job), work As Action(Of CancellationToken, Action(Of ProgressInfo))) As Task(Of Boolean)
        Dim kinds = jobs.Select(Function(j) ArchiveTool.KindByName(j.Archive)).Where(Function(k) k.HasValue).Select(Function(k) k.Value).Distinct().ToList()
        ' A file with another ending can still be any of them.
        For Each j In jobs.Where(Function(x) File.Exists(x.Archive))
            Try
                Dim k = ArchiveTool.KindOf(j.Archive)
                If k.HasValue AndAlso Not kinds.Contains(k.Value) Then kinds.Add(k.Value)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException ' its own line will say so
            End Try
        Next
        If kinds.Contains(ArchiveKind.Rar) AndAlso Not RarAllowed(ArchiveKind.Rar) Then Return False
        Return Await Run(Sub(ct, p)
                               If kinds.Any(Function(k) k = ArchiveKind.Zip OrElse k = ArchiveKind.SevenZip) Then _store.GetSeven(ct, p)
                               If kinds.Contains(ArchiveKind.Rar) AndAlso RarPath() = "" Then _store.GetRar(ct, p)
                               If kinds.Contains(ArchiveKind.Omni) Then _store.GetOmni(ct, p)
                               work(ct, p)
                           End Sub)
    End Function

    ''' <summary>Tests the archives of the ticked lines. Lines whose archive has not been made yet are left out.</summary>
    Private Async Function TestJobs() As Task
        If _cts IsNot Nothing Then Return
        Dim jobs = Ticked().Where(Function(j) File.Exists(j.Archive)).ToList()
        If jobs.Count = 0 Then _status.Text = T("Δεν υπάρχει ακόμα συμπιεσμένο αρχείο για δοκιμή.", "There is no archive to test yet.") : Return
        If Not Await RunWithTools(jobs, Sub(ct, p) _runner.Test(jobs, ct, p, AddressOf Repaint)) Then Return
        Dim bad = jobs.Where(Function(j) j.Tested = "").Count()
        _status.Text = If(bad = 0, T("Η δοκιμή πέτυχε. Αρχεία που δοκιμάστηκαν: ", "Test passed. Archives tested: ") & jobs.Count, T("Δεν πέρασαν τη δοκιμή: ", "Did not pass the test: ") & bad & T(" από ", " of ") & jobs.Count)
    End Function

    Private Async Function SyncAll(confirm As Boolean) As Task
        If Ticked().Any(Function(j) j.Status = JobStatus.Fresh) Then Return
        Dim jobs = Ticked().Where(Function(j) j.Status = JobStatus.Todo).ToList()
        If jobs.Count = 0 OrElse (confirm AndAlso Not Agree(jobs)) Then Return
        If Not Await Run(Sub(ct, p) _runner.Sync(jobs, ct, p, AddressOf Repaint)) Then Return
        SelectJobs(jobs)
        Dim bad = jobs.Where(Function(j) j.Status = JobStatus.Failed OrElse j.Status = JobStatus.Partly).Count()
        _status.Text = If(bad = 0, T("Έγιναν όλα.", "All done."), T("Τέλος. Γραμμές με πρόβλημα: ", "Finished. Lines with a problem: ") & bad)
    End Function

    Private Function Agree(jobs As List(Of Job)) As Boolean
        Dim sum = PlanCount.Sum(jobs.Select(Function(j) j.Plan)), lines As New List(Of (Text As String, Warn As Boolean))
        lines.Add((T("Θα αλλάξουν: ", "These will change: ") & Names(jobs, Function(p) 1), False))
        lines.Add((sum.Text(), False))
        If sum.Older > 0 Then lines.Add((T("Προσοχή! Νεότερα αρχεία που θα αντικατασταθούν από παλιότερα: ", "Careful! Newer files that will be replaced by older ones: ") & sum.Older & "  (" & Names(jobs, Function(p) p.Older) & ")", True))
        If sum.Deletes > 0 Then lines.Add((T("Διαγράφονται όσα δεν υπάρχουν στην άλλη πλευρά: ", "What is not on the other side will be deleted: ") & sum.Deletes & "  (" & Names(jobs, Function(p) p.Deletes) & ")", True))
        If jobs.Any(Function(j) j.ToArchive AndAlso j.Result.Archive.IsSolid AndAlso j.Plan.Replaces + j.Plan.Deletes > 0) Then
            lines.Add((T("Solid αρχείο: για να αλλάξει ή να διαγραφεί κάτι, συμπιέζονται πάλι και τα υπόλοιπα, γι' αυτό αργεί: ", "Solid archive: to change or delete something, the rest is compressed again too, so it takes longer: ") &
                       Names(jobs, Function(p) If(jobs.Any(Function(j) j.Plan Is p AndAlso j.ToArchive AndAlso j.Result.Archive.IsSolid), p.Replaces + p.Deletes, 0)), False))
        End If
        If jobs.Any(Function(j) j.ToArchive AndAlso j.Result.Archive.Kind = ArchiveKind.Omni) Then
            lines.Add((T("Το .omni είναι δοκιμαστικό και η μορφή του μπορεί ακόμα να αλλάξει. Κράτα και τα αρχικά αρχεία.", "The .omni format is experimental and may still change. Keep the original files too."), False))
            Dim older = jobs.Where(Function(j) j.ToArchive AndAlso j.Result.Archive.Exists AndAlso j.Result.Archive.Kind = ArchiveKind.Omni AndAlso OmniTool.FormatOf(j.Archive) < OmniTool.NewestFormat).ToList()
            If older.Count > 0 Then lines.Add((T("Περνάνε στη νέα μορφή .omni και μετά ανοίγουν μόνο με OmniArchiver 1.5.0 ή νεότερο: ", "These move to the newer .omni format and then open only with OmniArchiver 1.5.0 or newer: ") & Names(older, Function(p) 1), True))
        End If
        lines.Add((T("Χρόνος: ", "Time: ") & Fmt.About(sum.Seconds) & Guessed(sum.Rough), False))
        If jobs.All(Function(j) RecycleBin.Has(If(j.ToArchive, j.Archive, j.Folder))) Then
            lines.Add((T("Ό,τι αντικατασταθεί ή διαγραφεί θα πάει στον Κάδο Ανακύκλωσης.", "What is replaced or deleted goes to the Recycle Bin."), False))
        Else
            lines.Add((T("Κάποιος δίσκος ίσως δεν έχει Κάδο Ανακύκλωσης: εκεί, ό,τι αντικατασταθεί ή διαγραφεί μπορεί να χαθεί οριστικά.", "One of the drives may have no Recycle Bin: there, what is replaced or deleted can be lost for good."), True))
        End If
        Using d As New ConfirmDialog(T("Συγχρονισμός", "Synchronize"), lines, T("Συγχρονισμός", "Synchronize"))
            Return d.ShowDialog(Me) = DialogResult.OK
        End Using
    End Function

    Private Shared Function Guessed(rough As Boolean) As String
        Return If(rough, T(" (χοντρική εκτίμηση την πρώτη φορά)", " (a rough guess the first time)"), "")
    End Function

    Private Shared Function Names(jobs As List(Of Job), n As Func(Of PlanCount, Integer)) As String
        Dim all = jobs.Where(Function(j) n(j.Plan) > 0).Select(Function(j) Path.GetFileName(If(j.ToArchive, j.Archive, j.Folder))).ToList()
        Return String.Join(", ", all.Take(4)) & If(all.Count > 4, "…", "")
    End Function

    Private Async Function RecompressNow() As Task
        Dim j = Selected().FirstOrDefault(), level1 As Integer
        If j Is Nothing OrElse j.Result Is Nothing Then Return
        Dim arc = j.Result.Archive
        Lang.ArchiveName = ArchiveTool.KindName(arc.Kind)
        Using d As New RecompressDialog(Enumerable.Range(0, 6).Select(Function(n) JobDialog.LevelName(n)), Engine.PackingOf(arc, j.Folder, j.Result.Items, j.Level).Level, New FileInfo(arc.FilePath).Length, arc.FilePath,
                                        Function(n)
                                            Dim f = _engine.ForecastRecompress(arc, n)
                                            Return T("Χρόνος: ", "Time: ") & Fmt.About(f.Seconds) & Guessed(f.Rough)
                                        End Function, Not RecycleBin.Has(arc.FilePath))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            level1 = d.Level
        End Using
        Await Run(Sub(ct, p) _runner.Recompress(j, level1, ct, p))
        SelectJobs({j})
    End Function

    ' ------------------------------------------------------------ new version

    Protected Overrides Async Sub OnShown(e As EventArgs)
        MyBase.OnShown(e)
        If TestFolder <> "" Then
            Await SelfTest(TestFolder)
            Close()
        ElseIf _s.CheckUpdates Then
            Await LookForUpdate(False)
        End If
    End Sub

    Private Async Function LookForUpdate(asked As Boolean) As Task
        Dim info As UpdateInfo, problem = ""
        Try
            info = Await Updater.CheckAsync()
        Catch ex As Exception
            problem = ex.Message
            info = Nothing
        End Try
        If IsDisposed Then Return
        If info Is Nothing Then
            If asked Then Warn(If(problem = "", T("Έχεις την τελευταία έκδοση: ", "You have the latest version: ") & Updater.Current().ToString(3), T("Δεν έγινε ο έλεγχος: ", "The check failed: ") & problem))
            Return
        End If
        If _cts IsNot Nothing Then Return ' a job has started meanwhile; the next start asks again
        Using d As New ConfirmDialog(T("Νέα έκδοση ", "New version ") & info.Version.ToString(3), {(If(info.Notes = "", T("Διορθώσεις και βελτιώσεις.", "Fixes and improvements."), info.Notes), False)}, T("Ενημέρωση", "Update"))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
        End Using
        If Not Await Run(Sub(ct, p)
                              p(New ProgressInfo With {.Text = T("Κατεβάζω τη νέα έκδοση…", "Downloading the new version…")})
                              Try
                                  Updater.DownloadAsync(info).GetAwaiter().GetResult()
                              Catch ex As Exception When TypeOf ex IsNot SyncException
                                  Throw New SyncException(T("Η ενημέρωση δεν έγινε: ", "The update failed: ") & ex.Message)
                              End Try
                          End Sub) Then Return
        If Updater.Pending Then Close()
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _cts IsNot Nothing Then
            e.Cancel = True
            Warn(T("Τρέχει μια εργασία. Πάτα πρώτα «Διακοπή».", "Work is in progress. Press ""Stop"" first."))
        ElseIf TestFolder = "" Then
            _s.Save()
        End If
        MyBase.OnFormClosing(e)
    End Sub

    ' ------------------------------------------------------------ automatic test

    ''' <summary>Set by --selftest: works through all formats with made-up files, writes pictures and a report there, and closes.</summary>
    Public Property TestFolder As String = ""

    Private Sub Shot(f As Form, name1 As String)
        f.Refresh()
        Using b As New Bitmap(f.Width, f.Height)
            f.DrawToBitmap(b, New Rectangle(0, 0, f.Width, f.Height))
            b.Save(Path.Combine(TestFolder, name1 & ".png"))
        End Using
    End Sub

    Private Async Function SelfTest(out As String) As Task
        Dim log As New List(Of String), bad = 0
        Dim check = Sub(what As String, ok As Boolean)
                        log.Add(If(ok, "ok    ", "FAIL  ") & what)
                        If Not ok Then bad += 1
                    End Sub
        Dim root = Path.Combine(Path.GetTempPath(), "PackTwin-test")
        Dim clean = Sub()
                        If Directory.Exists(root) Then Directory.Delete(root, True)
                        _s.Jobs.Clear() : Fill()
                    End Sub
        Try
            Directory.CreateDirectory(out)
            For Each kind In {".7z", ".zip", ".rar", ".omni"}
                clean()
                Dim folder = Path.Combine(root, T("Έγγραφα", "Documents")), arc = folder & kind, sub1 = Path.Combine(folder, T("Συνταγές", "Recipes"))
                Directory.CreateDirectory(sub1)
                Dim big = Path.Combine(folder, "2026.csv"), cake = Path.Combine(sub1, T("βασιλόπιτα.txt", "cake.txt")), notes = Path.Combine(folder, T("ιδέες.txt", "ideas.txt"))
                File.WriteAllLines(big, Enumerable.Range(1, 200000).Select(Function(n) n & ";" & n * 7))
                File.WriteAllText(cake, "1") : File.WriteAllText(notes, "2")
                For Each f In {big, cake, notes} : File.SetLastWriteTime(f, New Date(2026, 7, 1, 10, 0, 0)) : Next
                Dim j As New Job With {.Folder = folder, .Archive = arc}
                _s.Jobs.Add(j) : Fill()
                check(kind & " no synchronizing before comparing", Not _sync.Enabled)
                Await SyncAll(False)
                check(kind & " nothing was made without comparing", Not File.Exists(arc))
                Await CompareJobs({j})
                check(kind & " shows the files that will be added", _sync.Enabled AndAlso _shown.Where(Function(x) Not x.Item.IsDir).Count() = 3)
                Await SyncAll(False)
                check(kind & " new archive", File.Exists(arc) AndAlso j.Status = JobStatus.Done AndAlso j.LastReport.Added = 3)
                Await CompareJobs({j})
                check(kind & " all the same", j.Status = JobStatus.Same AndAlso _shown.Count = 0 AndAlso Not _sync.Enabled)
                File.Delete(cake) : File.WriteAllText(notes, "changed") : File.WriteAllText(Path.Combine(folder, T("Λίστα δώρων.txt", "Gifts.txt")), "new")
                j.DeleteExtra = True
                Await CompareJobs({j})
                check(kind & " shows one added, one updated, one deleted", _shown.Count = 3 AndAlso j.Plan.Adds = 1 AndAlso j.Plan.Replaces = 1 AndAlso j.Plan.Deletes = 1)
                Await SyncAll(False)
                check(kind & " add, update, delete", j.LastReport.Added = 1 AndAlso j.LastReport.Replaced = 1 AndAlso j.LastReport.Deleted = 1 AndAlso j.Status = JobStatus.Done)
                Await TestJobs()
                check(kind & " test after synchronizing", j.Status = JobStatus.Done AndAlso j.Tested <> "")
                check(kind & " old archive went to the Recycle Bin", Directory.GetFiles(root).Length = 1)
                Await CompareJobs({j})
                Await Run(Sub(ct, p) _runner.Recompress(j, 5, ct, p))
                check(kind & " compress again", j.Status = JobStatus.Done)
                Await CompareJobs({j})
                check(kind & " same after compressing again", j.Status = JobStatus.Same AndAlso Directory.GetFileSystemEntries(root).Length = 2)
                If kind <> ".7z" Then check(kind & " level is written in it", Engine.PackingOf(j.Result.Archive, folder, j.Result.Items, -1).Level = 5)
                File.Delete(big) : File.WriteAllText(Path.Combine(folder, "extra.txt"), "e")
                j.ToArchive = False
                Await CompareJobs({j})
                Await SyncAll(False)
                check(kind & " back to the folder", j.LastReport.Added = 1 AndAlso j.LastReport.Deleted = 1 AndAlso New FileInfo(big).Length > 2000000)
            Next

            ' Several lines, one of them damaged: the others must still be done.
            clean()
            Dim photos = T("Φωτογραφίες", "Photos"), music = T("Μουσική", "Music"), work = T("Εργασίες", "Work")
            For Each t1 In {photos, music, work}
                Directory.CreateDirectory(Path.Combine(root, t1))
                For n = 1 To 3 : File.WriteAllText(Path.Combine(root, t1, t1 & " " & n & ".txt"), New String("x"c, n * 40000)) : Next
                _s.Jobs.Add(New Job With {.Folder = Path.Combine(root, t1), .Archive = Path.Combine(root, t1 & If(t1 = photos, ".rar", If(t1 = music, ".zip", ".7z")))})
            Next
            Fill()
            Await CompareJobs(_s.Jobs.Take(2).ToList())
            _s.Jobs(2).Checked = False
            Await SyncAll(False)
            _s.Jobs(2).Checked = True
            File.WriteAllText(_s.Jobs(2).Archive, "not an archive")
            File.WriteAllText(Path.Combine(root, photos, photos & " 1.txt"), "changed") : File.WriteAllText(Path.Combine(root, photos, photos & " 4.txt"), "new")
            File.Delete(Path.Combine(root, music, music & " 2.txt")) : File.WriteAllText(Path.Combine(root, music, music & " 5.txt"), "new")
            _s.Jobs(1).DeleteExtra = True
            Await CompareJobs(_s.Jobs.ToList())
            check("several lines: files of all of them are shown", _shown.Count = 4)
            Shot(Me, "window")
            SelectJobs({_s.Jobs(0)})
            Shot(Me, "window-one")
            Await SyncAll(False)
            check("several lines done: " & String.Join(" | ", _s.Jobs.Select(Function(x) x.Status.ToString() & " " & x.Message)), _s.Jobs(0).Status = JobStatus.Done AndAlso _s.Jobs(1).Status = JobStatus.Done AndAlso _s.Jobs(2).Status = JobStatus.Failed)
            Await TestJobs()
            check("test: two good, one damaged", _s.Jobs(0).Tested <> "" AndAlso _s.Jobs(1).Tested <> "" AndAlso _s.Jobs(2).Tested = "")
            Shot(Me, "window-done")
            Using d As New SettingsDialog(_s, WinRar.Find(""))
                d.Show(Me) : Shot(d, "settings")
            End Using
            Using d As New JobDialog(_s.Jobs(0), False)
                d.Show(Me) : Shot(d, "edit")
            End Using
            clean()
            Shot(Me, "window-empty")
        Catch ex As Exception
            check("stopped: " & ex.ToString(), False)
        End Try
        File.WriteAllLines(Path.Combine(out, "selftest.txt"), log.Append(If(bad = 0, "ALL OK", bad & " FAILED")))
    End Function
End Class

Public Module Program
    <STAThread>
    Public Sub Main(args As String())
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        If args.Contains("--get-tools") Then Environment.Exit(GetTools())
        Updater.RemoveOld()
        ' For the automatic test of the self-update: takes the newest release without asking.
        If args.Contains("--update-now") Then
            Dim info = Task.Run(Function() Updater.CheckAsync()).GetAwaiter().GetResult()
            If info Is Nothing Then Environment.Exit(3)
            Task.Run(Function() Updater.DownloadAsync(info)).GetAwaiter().GetResult()
            Updater.Finish()
            Return
        End If
        Dim at = Array.IndexOf(args, "--selftest"), test = If(at >= 0 AndAlso at + 1 < args.Length, args(at + 1), "")
        Dim s = If(test = "", Settings.Load(), New Settings With {.Language = If(args.Contains("--en"), "en", "el"), .CheckUpdates = False})
        If at >= 0 Then args = {}
        Dim folder = args.FirstOrDefault(Function(a) Directory.Exists(a)), rar = args.FirstOrDefault(Function(a) Not Directory.Exists(a) AndAlso (File.Exists(a) OrElse ArchiveTool.KindByName(a).HasValue))
        Do
            Lang.Greek = If(s.Language = "", Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName = "el", s.Language = "el")
            Using f As New MainForm(s, If(folder, ""), If(rar, ""))
                f.TestFolder = test
                Application.Run(f)
                If Not f.RestartWanted Then Exit Do
            End Using
        Loop
        If Updater.Pending Then Updater.Finish()
    End Sub

    ''' <summary>Downloads all tools, for the automatic test.</summary>
    Private Function GetTools() As Integer
        Dim store = ToolStore.Locate(AppContext.BaseDirectory, Path.GetTempPath())
        Try
            store.GetRar(CancellationToken.None, Sub(p) Return)
            store.GetOmni(CancellationToken.None, Sub(p) Return)
            Return 0
        Catch ex As SyncException
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "get-tools.txt"), ex.Message)
            Return 1
        End Try
    End Function
End Module
