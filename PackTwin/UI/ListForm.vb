Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>Folder and archive of one line.</summary>
Public Class JobDialog
    Inherits DialogBase
    Private ReadOnly _folder As New TextBox With {.Width = 420}
    Private ReadOnly _archive As New TextBox With {.Width = 420}
    Private ReadOnly _way As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 420, .Margin = New Padding(3, 0, 0, 10)}
    Private ReadOnly _delete As New CheckBox With {.AutoSize = True}
    Private ReadOnly _job As Job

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
                                            Using d As New OpenFileDialog With {.CheckFileExists = False, .DefaultExt = "zip", .Filter = ListForm.ArchiveFilter}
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
                _job.Reset()
            End If
        End If
        MyBase.OnFormClosing(e)
    End Sub
End Class

''' <summary>Several folders with their archives, compared and synchronized in one go.</summary>
Public Class ListForm
    Inherits Form

    Private ReadOnly _s As Settings, _engine As Engine
    Private ReadOnly _ready As Func(Of IEnumerable(Of ArchiveKind), Form, Boolean), _tools As Action(Of IEnumerable(Of ArchiveKind), CancellationToken, Action(Of ProgressInfo))
    Private ReadOnly _runner As JobRunner
    Private ReadOnly _grid As New SmoothGrid, _bar As New ThinBar With {.Dock = DockStyle.Fill, .Visible = False, .Margin = New Padding(0, 0, 0, 4)}
    Private ReadOnly _status As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft, .AutoEllipsis = True, .UseMnemonic = False}
    Private ReadOnly _empty As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Theme.Muted, .BackColor = Theme.Card, .UseMnemonic = False}
    Private ReadOnly _add As Button, _many As Button, _edit As Button, _remove As Button, _open As Button, _compare As Button, _sync As Button, _stop As Button
    Private WithEvents _clock As New System.Windows.Forms.Timer With {.Interval = 500}
    Private _cts As CancellationTokenSource, _last As ProgressInfo, _lastAt As Long, _start As Long

    Public Shared ReadOnly Property ArchiveFilter As String
        Get
            Return "RAR, ZIP, 7z|*.rar;*.zip;*.7z;*.cbr;*.cbz;*.cb7;*.7z.001;*.zip.001|" & T("Όλα", "All") & "|*.*"
        End Get
    End Property

    ''' <summary>The line to show in the main window.</summary>
    Public Property OpenJob As Job

    Public Sub New(s As Settings, engine As Engine, ready As Func(Of IEnumerable(Of ArchiveKind), Form, Boolean),
                   tools As Action(Of IEnumerable(Of ArchiveKind), CancellationToken, Action(Of ProgressInfo)))
        _s = s : _engine = engine : _ready = ready : _tools = tools
        _runner = New JobRunner(engine, AddressOf AskPassword) With {.TestAfter = s.TestAfter, .CheckContents = s.CheckContents,
            .LevelOf = Function(j) If(_s.Pairs.FirstOrDefault(Function(p) p.Folder.Equals(j.Folder, StringComparison.OrdinalIgnoreCase) AndAlso p.Rar.Equals(j.Archive, StringComparison.OrdinalIgnoreCase))?.Level, -1)}
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96, 96) : AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 9.75F)
        Text = "PackTwin - " & T("Λίστα αρχείων", "Archive list") : BackColor = Theme.Back : ForeColor = Theme.Ink
        ClientSize = New Size(1080, 560) : MinimumSize = New Size(860, 420) : StartPosition = FormStartPosition.CenterParent
        ShowInTaskbar = False : MinimizeBox = False : AllowDrop = True
        Using st = GetType(ListForm).Assembly.GetManifestResourceStream("app.ico") : Icon = New Icon(st) : End Using

        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(14, 12, 14, 10), .ColumnCount = 1, .RowCount = 4}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize)) : root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.Absolute, 18)) : root.RowStyles.Add(New RowStyle(SizeType.AutoSize))

        Dim top As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .WrapContents = False, .Margin = New Padding(0)}
        _add = Theme.MakeButton(T("Προσθήκη…", "Add…")) : _many = Theme.MakeButton(T("Πολλά αρχεία…", "Several archives…"))
        _edit = Theme.MakeButton(T("Αλλαγή…", "Edit…")) : _remove = Theme.MakeButton(T("Αφαίρεση", "Remove")) : _open = Theme.MakeButton(T("Άνοιγμα στο κύριο παράθυρο", "Open in the main window"))
        For Each b In {_add, _many, _edit, _remove, _open} : top.Controls.Add(b) : Next
        _add.Margin = New Padding(0, 4, 4, 4)
        root.Controls.Add(top, 0, 0)

        BuildGrid()
        Dim holder As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 4, 0, 6), .BackColor = Theme.Line, .Padding = New Padding(1)}
        _empty.Text = T("Η λίστα είναι άδεια. Πρόσθεσε έναν φάκελο με το συμπιεσμένο του," & vbCrLf & "ή σύρε εδώ πολλούς φακέλους ή αρχεία μαζί.", "The list is empty. Add a folder with its archive," & vbCrLf & "or drag several folders or archives here.")
        holder.Controls.Add(_grid) : holder.Controls.Add(_empty) : _empty.BringToFront()
        root.Controls.Add(holder, 0, 1)
        root.Controls.Add(_bar, 0, 2)

        Dim foot As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 4, .Margin = New Padding(0)}
        foot.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        For i = 1 To 3 : foot.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : Next
        _stop = Theme.MakeButton(T("Διακοπή", "Stop")) : _stop.Visible = False
        _compare = Theme.MakeButton(T("Σύγκριση όλων", "Compare all")) : _compare.Padding = New Padding(12, 6, 12, 6)
        _sync = Theme.MakeButton(T("Συγχρονισμός όλων", "Synchronize all"), True) : _sync.Padding = New Padding(14, 6, 14, 6)
        foot.Controls.Add(_status, 0, 0) : foot.Controls.Add(_stop, 1, 0) : foot.Controls.Add(_compare, 2, 0) : foot.Controls.Add(_sync, 3, 0)
        root.Controls.Add(foot, 0, 3)
        Controls.Add(root)
        ResumeLayout(True)

        AddHandler _add.Click, Sub()
                                   Dim j As New Job
                                   Using d As New JobDialog(j, True)
                                       If d.ShowDialog(Me) = DialogResult.OK Then AddJobs({j})
                                   End Using
                               End Sub
        AddHandler _many.Click, Sub()
                                    Using d As New OpenFileDialog With {.Multiselect = True, .Filter = ArchiveFilter, .Title = T("Διάλεξε όσα αρχεία θέλεις", "Choose as many archives as you like")}
                                        If d.ShowDialog(Me) = DialogResult.OK Then AddJobs(d.FileNames.Select(Function(f) Job.FromArchive(f)))
                                    End Using
                                End Sub
        AddHandler _edit.Click, Sub() EditJob()
        AddHandler _remove.Click, Sub()
                                      For Each j In Selected() : _s.Jobs.Remove(j) : Next
                                      Changed()
                                  End Sub
        AddHandler _open.Click, Sub()
                                    Dim j = Selected().FirstOrDefault()
                                    If j Is Nothing Then Return
                                    OpenJob = j
                                    Close()
                                End Sub
        AddHandler _compare.Click, Async Sub() Await CompareAll()
        AddHandler _sync.Click, Async Sub() Await SyncAll(True)
        AddHandler _stop.Click, Sub()
                                    _cts?.Cancel()
                                    _stop.Enabled = False
                                End Sub
        Fill()
    End Sub

    ' ------------------------------------------------------------ the list

    Private Sub BuildGrid()
        With _grid
            .Dock = DockStyle.Fill : .ReadOnly = True : .RowHeadersVisible = False : .BorderStyle = BorderStyle.None : .VirtualMode = True
            .AllowUserToAddRows = False : .AllowUserToDeleteRows = False : .AllowUserToResizeRows = False
            .SelectionMode = DataGridViewSelectionMode.FullRowSelect : .BackgroundColor = Theme.Card : .GridColor = Color.FromArgb(234, 236, 241)
            .CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal : .EnableHeadersVisualStyles = False
            .ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None : .ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            .ColumnHeadersHeight = 32 : .RowTemplate.Height = 32 : .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            Dim head = Color.FromArgb(236, 238, 243)
            .ColumnHeadersDefaultCellStyle = New DataGridViewCellStyle With {.BackColor = head, .ForeColor = Theme.Muted, .SelectionBackColor = head, .SelectionForeColor = Theme.Muted, .Padding = New Padding(4, 0, 0, 0)}
            .DefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Theme.Card, .ForeColor = Theme.Ink, .SelectionBackColor = Color.FromArgb(222, 238, 236), .SelectionForeColor = Theme.Ink, .Padding = New Padding(4, 0, 0, 0)}
            .Columns.Add(New DataGridViewCheckBoxColumn With {.Width = 34, .AutoSizeMode = DataGridViewAutoSizeColumnMode.None, .Resizable = DataGridViewTriState.False})
            .Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Φάκελος", "Folder"), .FillWeight = 30})
            .Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = "", .Width = 44, .AutoSizeMode = DataGridViewAutoSizeColumnMode.None, .Resizable = DataGridViewTriState.False,
                         .DefaultCellStyle = New DataGridViewCellStyle With {.Alignment = DataGridViewContentAlignment.MiddleCenter, .Padding = New Padding(0), .Font = New Font("Segoe UI", 12.0F, FontStyle.Bold)}})
            .Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Συμπιεσμένο", "Archive"), .FillWeight = 30})
            .Columns.Add(New DataGridViewCheckBoxColumn With {.HeaderText = T("Διαγραφές", "Deletions"), .Width = 84, .AutoSizeMode = DataGridViewAutoSizeColumnMode.None})
            .Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = T("Κατάσταση", "Status"), .FillWeight = 34})
            For Each c As DataGridViewColumn In .Columns : c.SortMode = DataGridViewColumnSortMode.NotSortable : Next
            .Columns(2).ToolTipText = T("Κλικ στο βέλος για να αλλάξει η κατεύθυνση", "Click the arrow to change the direction")
            .Columns(4).ToolTipText = T("Διαγραφή όσων δεν υπάρχουν στην άλλη πλευρά", "Delete what is not on the other side")
        End With
        AddHandler _grid.CellValueNeeded, Sub(o, e)
                                              If e.RowIndex >= _s.Jobs.Count Then Return
                                              Dim j = _s.Jobs(e.RowIndex)
                                              Select Case e.ColumnIndex
                                                  Case 0 : e.Value = j.Checked
                                                  Case 1 : e.Value = If(j.Folder = "", T("(διάλεξε φάκελο)", "(choose a folder)"), Shown(j.Folder))
                                                  Case 2 : e.Value = If(j.ToArchive, "→", "←")
                                                  Case 3 : e.Value = If(j.Archive = "", T("(διάλεξε αρχείο)", "(choose an archive)"), Shown(j.Archive))
                                                  Case 4 : e.Value = j.DeleteExtra
                                                  Case 5 : e.Value = If(j.Status = JobStatus.Fresh, T("Δεν έχει συγκριθεί", "Not compared yet"), j.Message)
                                              End Select
                                          End Sub
        AddHandler _grid.CellFormatting, Sub(o, e)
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
        AddHandler _grid.CellToolTipTextNeeded, Sub(o, e) If e.RowIndex >= 0 AndAlso e.RowIndex < _s.Jobs.Count AndAlso {1, 3, 5}.Contains(e.ColumnIndex) Then e.ToolTipText = If(e.ColumnIndex = 1, _s.Jobs(e.RowIndex).Folder, If(e.ColumnIndex = 3, _s.Jobs(e.RowIndex).Archive, _s.Jobs(e.RowIndex).Message))
        AddHandler _grid.CellClick, Sub(o, e)
                                        If e.RowIndex < 0 OrElse e.RowIndex >= _s.Jobs.Count OrElse _cts IsNot Nothing Then Return
                                        Dim j = _s.Jobs(e.RowIndex)
                                        Select Case e.ColumnIndex
                                            Case 0 : j.Checked = Not j.Checked
                                            Case 2 : j.ToArchive = Not j.ToArchive : j.DeleteExtra = False : j.Reset() ' ticked for one side must not count for the other
                                            Case 4 : j.DeleteExtra = Not j.DeleteExtra : j.Reset()
                                            Case Else : Return
                                        End Select
                                        Changed()
                                    End Sub
        AddHandler _grid.CellDoubleClick, Sub(o, e) If e.RowIndex >= 0 AndAlso {1, 3, 5}.Contains(e.ColumnIndex) Then EditJob()
        AddHandler _grid.SelectionChanged, Sub() Buttons()
        AddHandler _grid.KeyDown, Sub(o, e)
                                      If _cts IsNot Nothing Then Return
                                      If e.KeyCode = Keys.Delete Then _remove.PerformClick() : e.Handled = True
                                      If e.KeyCode = Keys.Enter Then EditJob() : e.Handled = True
                                  End Sub
    End Sub

    ''' <summary>The name first: in a narrow column the end of a long path would be cut off.</summary>
    Private Shared Function Shown(file As String) As String
        Dim name1 = Path.GetFileName(file)
        Return If(name1 = "", file, name1 & "   (" & Path.GetDirectoryName(file) & ")")
    End Function

    Private Function Selected() As List(Of Job)
        Return _grid.SelectedRows.Cast(Of DataGridViewRow).Select(Function(r) r.Index).Where(Function(i) i < _s.Jobs.Count).OrderBy(Function(i) i).Select(Function(i) _s.Jobs(i)).ToList()
    End Function

    Private Sub EditJob()
        Dim j = Selected().FirstOrDefault()
        If j Is Nothing OrElse _cts IsNot Nothing Then Return
        Using d As New JobDialog(j, False)
            If d.ShowDialog(Me) = DialogResult.OK Then Changed()
        End Using
    End Sub

    Private Sub AddJobs(jobs As IEnumerable(Of Job))
        For Each j In jobs
            If Not _s.Jobs.Any(Function(x) x.Folder.Equals(j.Folder, StringComparison.OrdinalIgnoreCase) AndAlso x.Archive.Equals(j.Archive, StringComparison.OrdinalIgnoreCase)) Then _s.Jobs.Add(j)
        Next
        Changed()
    End Sub

    Private Sub Changed()
        _s.Save()
        Fill()
    End Sub

    Private Sub Fill()
        If _grid.RowCount <> _s.Jobs.Count Then _grid.RowCount = 0 : _grid.RowCount = _s.Jobs.Count
        _grid.Invalidate()
        _empty.Visible = _s.Jobs.Count = 0
        Buttons()
        If _cts IsNot Nothing Then Return
        Dim on1 = Ticked(), sum = PlanCount.Sum(on1.Where(Function(j) j.Status = JobStatus.Todo).Select(Function(j) j.Plan))
        _status.Text = If(sum.Any, T("Θα γίνουν: ", "To do: ") & sum.Text() & "  ·  " & T("χρόνος: ", "time: ") & Fmt.About(sum.Seconds), "")
    End Sub

    Private Function Ticked() As List(Of Job)
        Return _s.Jobs.Where(Function(j) j.Checked).ToList()
    End Function

    Private Sub Buttons()
        Dim free = _cts Is Nothing, n = _grid.SelectedRows.Count
        _add.Enabled = free : _many.Enabled = free : _edit.Enabled = free AndAlso n = 1 : _remove.Enabled = free AndAlso n > 0 : _open.Enabled = free AndAlso n = 1
        _compare.Enabled = free AndAlso Ticked().Count > 0 : _sync.Enabled = _compare.Enabled
    End Sub

    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If _cts Is Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        MyBase.OnDragEnter(e)
    End Sub
    Protected Overrides Sub OnDragDrop(e As DragEventArgs)
        If _cts Is Nothing Then
            Dim all = If(TryCast(e.Data.GetData(DataFormats.FileDrop), String()), {})
            ' Photos and Photos.zip dropped together are one line, not two: AddJobs leaves the second one out.
            AddJobs(all.Where(Function(f) Directory.Exists(f) OrElse ArchiveTool.KindByName(f).HasValue).Select(Function(f) If(Directory.Exists(f), Job.FromFolder(f), Job.FromArchive(f))))
        End If
        MyBase.OnDragDrop(e)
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
        Dim sent = 0L, lastText = ""
        Dim ui As New Progress(Of ProgressInfo)(Sub(p)
                                                    If _cts Is Nothing Then Return
                                                    _last = p : _lastAt = Environment.TickCount64
                                                    ShowProgress()
                                                End Sub)
        _last = Nothing : _start = Environment.TickCount64 : _clock.Start()
        _bar.Visible = True : _bar.Percent = -1 : _stop.Visible = True : _stop.Enabled = True : _compare.Visible = False : _sync.Visible = False
        Buttons()
        Dim note = ""
        Try
            Await Task.Run(Sub() work(_cts.Token, Sub(p)
                                                      If p.Text = lastText AndAlso Environment.TickCount64 - sent < 80 Then Return
                                                      sent = Environment.TickCount64 : lastText = p.Text
                                                      DirectCast(ui, IProgress(Of ProgressInfo)).Report(p)
                                                  End Sub))
            Return True
        Catch ex As OperationCanceledException
            note = T("Σταμάτησε. Όσα γράφουν «Έγινε» έχουν τελειώσει, τα υπόλοιπα δεν άλλαξαν.", "Stopped. Lines that say ""Done"" are finished, the others were not changed.")
            Return False
        Catch ex As Exception When TypeOf ex Is SyncException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            note = ex.Message
            Return False
        Finally
            _cts.Dispose() : _cts = Nothing
            _clock.Stop()
            _bar.Visible = False : _stop.Visible = False : _compare.Visible = True : _sync.Visible = True
            _s.Save()
            Fill()
            If note <> "" Then _status.Text = note
        End Try
    End Function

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
        BeginInvoke(Sub() _grid.Invalidate())
    End Sub

    Public Async Function CompareAll() As Task(Of Boolean)
        Dim jobs = Ticked()
        Dim kinds = jobs.Select(Function(j) ArchiveTool.KindByName(j.Archive)).Where(Function(k) k.HasValue).Select(Function(k) k.Value).Distinct().ToList()
        If Not _ready(kinds, Me) Then Return False
        Return Await Run(Sub(ct, p)
                             _tools(kinds, ct, p)
                             _runner.Compare(jobs, ct, p, AddressOf Repaint)
                         End Sub)
    End Function

    Public Async Function SyncAll(confirm As Boolean) As Task
        If Ticked().Any(Function(j) j.Status = JobStatus.Fresh OrElse j.Status = JobStatus.Failed OrElse j.Status = JobStatus.Partly) Then
            If Not Await CompareAll() Then Return
        End If
        Dim jobs = Ticked().Where(Function(j) j.Status = JobStatus.Todo).ToList()
        If jobs.Count = 0 Then
            If _status.Text = "" Then _status.Text = T("Δεν υπάρχει κάτι να γίνει.", "There is nothing to do.")
            Return
        End If
        If confirm AndAlso Not Agree(jobs) Then Return
        Dim ok = Await Run(Sub(ct, p) _runner.Sync(jobs, ct, p, AddressOf Repaint))
        If ok Then
            Dim bad = jobs.Where(Function(j) j.Status = JobStatus.Failed OrElse j.Status = JobStatus.Partly).Count()
            _status.Text = If(bad = 0, T("Έγιναν όλα.", "All done."), T("Τέλος. Γραμμές με πρόβλημα: ", "Finished. Lines with a problem: ") & bad)
        End If
    End Function

    Private Function Agree(jobs As List(Of Job)) As Boolean
        Dim sum = PlanCount.Sum(jobs.Select(Function(j) j.Plan)), lines As New List(Of (Text As String, Warn As Boolean))
        lines.Add((T("Γραμμές της λίστας που θα αλλάξουν: ", "Lines of the list that will change: ") & jobs.Count, False))
        lines.Add((T("Συνολικά ", "In total ") & sum.Text(), False))
        If sum.Older > 0 Then lines.Add((T("Προσοχή! Νεότερα αρχεία που θα αντικατασταθούν από παλιότερα: ", "Careful! Newer files that will be replaced by older ones: ") & sum.Older & Where(jobs, Function(p) p.Older), True))
        If sum.Deletes > 0 Then lines.Add((T("Διαγράφονται όσα δεν υπάρχουν στην άλλη πλευρά: ", "What is not on the other side will be deleted: ") & sum.Deletes & Where(jobs, Function(p) p.Deletes), True))
        lines.Add((T("Χρόνος: ", "Time: ") & Fmt.About(sum.Seconds), False))
        If jobs.All(Function(j) RecycleBin.Has(If(j.ToArchive, j.Archive, j.Folder))) Then
            lines.Add((T("Ό,τι αντικατασταθεί ή διαγραφεί θα πάει στον Κάδο Ανακύκλωσης.", "What is replaced or deleted goes to the Recycle Bin."), False))
        Else
            lines.Add((T("Κάποιος δίσκος ίσως δεν έχει Κάδο Ανακύκλωσης: εκεί, ό,τι αντικατασταθεί ή διαγραφεί μπορεί να χαθεί οριστικά.", "One of the drives may have no Recycle Bin: there, what is replaced or deleted can be lost for good."), True))
        End If
        Using d As New ConfirmDialog(T("Συγχρονισμός όλων", "Synchronize all"), lines, T("Συγχρονισμός", "Synchronize"))
            Return d.ShowDialog(Me) = DialogResult.OK
        End Using
    End Function

    Private Shared Function Where(jobs As List(Of Job), n As Func(Of PlanCount, Integer)) As String
        Dim names = jobs.Where(Function(j) n(j.Plan) > 0).Select(Function(j) Path.GetFileName(If(j.ToArchive, j.Archive, j.Folder))).ToList()
        Return "  (" & String.Join(", ", names.Take(4)) & If(names.Count > 4, "…", "") & ")"
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _cts IsNot Nothing Then
            e.Cancel = True
            MessageBox.Show(Me, T("Τρέχει μια εργασία. Πάτα πρώτα «Διακοπή».", "Work is in progress. Press ""Stop"" first."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End If
        MyBase.OnFormClosing(e)
    End Sub
End Class
