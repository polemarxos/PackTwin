Imports System.Drawing
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Private ReadOnly _s As Settings
    Private _rarTool As RarTool, _engine As Engine, _store As ToolStore, _book As SpeedBook, _last As ProgressInfo, _lastAt As Long, _startAt As Long
    Private WithEvents _clock As New System.Windows.Forms.Timer With {.Interval = 500}
    Private _res As CompareResult, _password As String = "", _dir As Direction = Direction.FolderToRar
    Private _shown As New List(Of CompareItem), _cts As CancellationTokenSource, _filling As Boolean

    Private ReadOnly _folder As New ComboBox With {.Anchor = AnchorStyles.Left Or AnchorStyles.Right, .Margin = New Padding(3, 0, 6, 0)}
    Private ReadOnly _rar As New ComboBox With {.Anchor = AnchorStyles.Left Or AnchorStyles.Right, .Margin = New Padding(3, 0, 6, 0)}
    Private ReadOnly _inside As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 230, .Margin = New Padding(6, 2, 0, 2), .Enabled = False}
    Private ReadOnly _level As New ComboBox With {.DropDownStyle = ComboBoxStyle.DropDownList, .Width = 230, .Margin = New Padding(6, 2, 0, 2)}
    Private ReadOnly _toRar As RadioButton, _toFolder As RadioButton
    Private ReadOnly _delete As CheckBox, _deep As CheckBox
    Private ReadOnly _compare As Button, _sync As Button, _again As Button, _cancel As Button, _settings As Button, _list As Button, _all As Button, _none As Button
    Private ReadOnly _filters As New List(Of RadioButton)
    Private ReadOnly _grid As New SmoothGrid
    Private ReadOnly _status As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft, .AutoEllipsis = True, .UseMnemonic = False}
    Private ReadOnly _bar As New ThinBar With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 0, 0, 4), .Visible = False}
    Private ReadOnly _note As New Label With {.Dock = DockStyle.Fill, .AutoSize = True, .ForeColor = Theme.Red, .Visible = False, .Margin = New Padding(0, 6, 0, 2), .UseMnemonic = False}
    Private ReadOnly _empty As New Label With {.Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleCenter, .ForeColor = Theme.Muted, .BackColor = Theme.Card, .UseMnemonic = False}
    Private ReadOnly _work As TableLayoutPanel

    Public Property RestartWanted As Boolean

    Public Sub New(s As Settings, Optional folder As String = "", Optional rar As String = "")
        _s = s
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96, 96) : AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 9.75F)
        Text = "PackTwin" : BackColor = Theme.Back : ForeColor = Theme.Ink
        ClientSize = New Size(1080, 700) : MinimumSize = New Size(980, 560) : StartPosition = FormStartPosition.CenterScreen
        Using st = GetType(MainForm).Assembly.GetManifestResourceStream("app.ico") : Icon = New Icon(st) : End Using
        AllowDrop = True

        Dim root As New TableLayoutPanel With {.Dock = DockStyle.Fill, .Padding = New Padding(14, 12, 14, 10), .ColumnCount = 1, .RowCount = 7}
        root.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))

        ' --- the two sides
        Dim sides As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .Margin = New Padding(0)}
        sides.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50)) : sides.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 50))
        Dim bf = Theme.MakeButton(T("Επιλογή…", "Browse…")), br = Theme.MakeButton(T("Επιλογή…", "Browse…"))
        Dim insideRow As New TableLayoutPanel With {.AutoSize = True, .ColumnCount = 2, .Margin = New Padding(0, 4, 0, 0)}
        insideRow.Controls.Add(New Label With {.Text = T("Θέση μέσα στο αρχείο:", "Place inside the archive:"), .AutoSize = True, .ForeColor = Theme.Muted, .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 4, 0, 0)})
        insideRow.Controls.Add(_inside)
        insideRow.Controls.Add(New Label With {.Text = T("Συμπίεση για όσα μπουν:", "Compression for new files:"), .AutoSize = True, .ForeColor = Theme.Muted, .Anchor = AnchorStyles.Left, .Margin = New Padding(0, 4, 0, 0)})
        insideRow.Controls.Add(_level)
        Dim hint As New Label With {.Text = T("Μπορείς και να σύρεις εδώ τον φάκελο και το συμπιεσμένο.", "You can also drag the folder and the archive here."), .AutoSize = True, .ForeColor = Theme.Muted, .Margin = New Padding(0, 6, 0, 0)}
        sides.Controls.Add(MakeSide(T("Φάκελος", "Folder"), Theme.Amber, _folder, bf, hint, New Padding(0, 0, 6, 0)), 0, 0)
        sides.Controls.Add(MakeSide(T("Συμπιεσμένο αρχείο (RAR, ZIP, 7z)", "Archive (RAR, ZIP, 7z)"), Theme.Packed, _rar, br, insideRow, New Padding(6, 0, 0, 0)), 1, 0)
        root.Controls.Add(sides, 0, 0)

        ' --- direction
        Dim row As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 3, .Margin = New Padding(0, 8, 0, 0)}
        row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : row.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim dirs As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0), .Anchor = AnchorStyles.Left}
        _toRar = Theme.MakeToggle("") : _toFolder = Theme.MakeToggle("")
        dirs.Controls.Add(_toRar) : dirs.Controls.Add(_toFolder)
        Dim opts As New FlowLayoutPanel With {.AutoSize = True, .FlowDirection = FlowDirection.TopDown, .WrapContents = False, .Margin = New Padding(8, 0, 0, 0), .Anchor = AnchorStyles.Left}
        _delete = New CheckBox With {.AutoSize = True, .Margin = New Padding(3, 1, 3, 1), .UseMnemonic = False}
        _deep = New CheckBox With {.AutoSize = True, .Margin = New Padding(3, 1, 3, 1), .Text = T("Σύγκριση και των περιεχομένων (πιο αργό)", "Compare the contents too (slower)"), .Checked = s.CheckContents}
        opts.Controls.Add(_delete) : opts.Controls.Add(_deep)
        Dim right As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0), .Anchor = AnchorStyles.Right}
        _settings = Theme.MakeButton(T("Ρυθμίσεις", "Settings")) : _compare = Theme.MakeButton(T("Σύγκριση", "Compare"), True)
        _list = Theme.MakeButton(T("Λίστα…", "List…"))
        right.Controls.Add(_list) : right.Controls.Add(_settings) : right.Controls.Add(_compare)
        row.Controls.Add(dirs, 0, 0) : row.Controls.Add(opts, 1, 0) : row.Controls.Add(right, 2, 0)
        root.Controls.Add(row, 0, 1)
        root.Controls.Add(_note, 0, 2)

        ' --- filters
        Dim fr As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .Margin = New Padding(0, 6, 0, 2)}
        fr.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : fr.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim chips As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        For i = 0 To 4
            Dim c = Theme.MakeToggle("") : _filters.Add(c) : chips.Controls.Add(c)
            AddHandler c.CheckedChanged, Sub(o, e) If DirectCast(o, RadioButton).Checked Then ShowItems()
        Next
        Dim ticks As New FlowLayoutPanel With {.AutoSize = True, .WrapContents = False, .Margin = New Padding(0)}
        _all = Theme.MakeButton(T("Τσεκάρισμα όλων", "Tick all")) : _none = Theme.MakeButton(T("Κανένα", "None"))
        ticks.Controls.Add(_all) : ticks.Controls.Add(_none)
        fr.Controls.Add(chips, 0, 0) : fr.Controls.Add(ticks, 1, 0)
        root.Controls.Add(fr, 0, 3)

        ' --- list
        BuildGrid()
        Dim holder As New Panel With {.Dock = DockStyle.Fill, .Margin = New Padding(0, 2, 0, 6), .BackColor = Theme.Line, .Padding = New Padding(1)}
        holder.Controls.Add(_grid) : holder.Controls.Add(_empty) : _empty.BringToFront()
        root.Controls.Add(holder, 0, 4)

        ' --- bottom
        root.Controls.Add(_bar, 0, 5)
        Dim foot As New TableLayoutPanel With {.Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 4, .Margin = New Padding(0)}
        foot.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : foot.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : foot.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize)) : foot.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        _cancel = Theme.MakeButton(T("Διακοπή", "Stop")) : _cancel.Visible = False
        _again = Theme.MakeButton(T("Συμπίεση όλων από την αρχή…", "Compress everything again…")) : _again.Padding = New Padding(10, 6, 10, 6)
        _sync = Theme.MakeButton(T("Συγχρονισμός", "Synchronize"), True) : _sync.Padding = New Padding(18, 6, 18, 6)
        foot.Controls.Add(_status, 0, 0) : foot.Controls.Add(_cancel, 1, 0) : foot.Controls.Add(_again, 2, 0) : foot.Controls.Add(_sync, 3, 0)
        root.Controls.Add(foot, 0, 6)
        For i = 0 To 6 : root.RowStyles.Add(If(i = 4, New RowStyle(SizeType.Percent, 100), If(i = 5, New RowStyle(SizeType.Absolute, 18), New RowStyle(SizeType.AutoSize)))) : Next
        _work = root
        Controls.Add(root)
        ResumeLayout(True)

        _store = ToolStore.Locate(AppContext.BaseDirectory, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackTwin"))
        _book = New SpeedBook(s.Speeds)
        _engine = New Engine(AddressOf ToolFor, AddressOf RecycleBin.Send, _book)
        _filling = True
        FillLevels()
        FillRecent()
        _folder.Text = folder : _rar.Text = rar
        If folder = "" AndAlso rar = "" AndAlso s.Pairs.Count > 0 Then _folder.Text = s.Pairs(0).Folder : _rar.Text = s.Pairs(0).Rar
        _filling = False
        _dir = If(s.ToRar, Direction.FolderToRar, Direction.RarToFolder)
        _toRar.Checked = s.ToRar : _toFolder.Checked = Not s.ToRar
        Retitle()
        DirectionTexts()

        AddHandler bf.Click, AddressOf PickFolder
        AddHandler br.Click, AddressOf PickRar
        AddHandler _folder.TextChanged, Sub() Forget()
        AddHandler _rar.TextChanged, Sub() Forget()
        AddHandler _folder.SelectionChangeCommitted, Sub() PickPair(_folder, _rar, Function(p) p.Folder, Function(p) p.Rar)
        AddHandler _rar.SelectionChangeCommitted, Sub() PickPair(_rar, _folder, Function(p) p.Rar, Function(p) p.Folder)
        AddHandler _toRar.CheckedChanged, Sub()
                                              _dir = If(_toRar.Checked, Direction.FolderToRar, Direction.RarToFolder)
                                              _s.ToRar = _toRar.Checked
                                              DirectionTexts() : ShowItems()
                                          End Sub
        AddHandler _delete.CheckedChanged, Sub() ShowItems()
        AddHandler _deep.CheckedChanged, Sub() _s.CheckContents = _deep.Checked
        AddHandler _compare.Click, Async Sub() Await CompareNow(Nothing)
        AddHandler _sync.Click, Async Sub() Await SyncNow()
        AddHandler _again.Click, Async Sub() Await RecompressNow()
        AddHandler _cancel.Click, Sub()
                                      _cts?.Cancel()
                                      _cancel.Enabled = False
                                  End Sub
        AddHandler _settings.Click, AddressOf OpenSettings
        AddHandler _list.Click, AddressOf OpenList
        AddHandler _level.SelectionChangeCommitted, Sub()
                                                        If _res IsNot Nothing Then _s.Remember(_folder.Text, _rar.Text, Level)
                                                    End Sub
        AddHandler _all.Click, Sub() TickShown(True)
        AddHandler _none.Click, Sub() TickShown(False)
        AddHandler _inside.SelectionChangeCommitted, Async Sub() Await CompareNow(If(_inside.SelectedIndex <= 0, "", CStr(_inside.SelectedItem)))
        _filters(0).Checked = True
        ShowItems()
    End Sub

    Private Shared Function MakeSide(title As String, accent As Color, box As ComboBox, browse As Button, below As Control, margin As Padding) As SideCard
        Dim c As New SideCard With {.Accent = accent, .Dock = DockStyle.Fill, .AutoSize = True, .ColumnCount = 2, .Margin = margin, .Padding = New Padding(16, 8, 8, 8)}
        c.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100)) : c.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        Dim l As New Label With {.Text = title, .AutoSize = True, .Font = New Font("Segoe UI Semibold", 11.25F), .ForeColor = accent, .Margin = New Padding(0)}
        If accent = Theme.Amber Then l.ForeColor = Color.FromArgb(150, 92, 6)
        c.Controls.Add(l, 0, 0) : c.SetColumnSpan(l, 2)
        c.Controls.Add(box, 0, 1) : c.Controls.Add(browse, 1, 1)
        c.Controls.Add(below, 0, 2) : c.SetColumnSpan(below, 2)
        Return c
    End Function

    Private Sub BuildGrid()
        With _grid
            .Dock = DockStyle.Fill : .VirtualMode = True : .ReadOnly = True : .RowHeadersVisible = False : .BorderStyle = BorderStyle.None
            .AllowUserToAddRows = False : .AllowUserToDeleteRows = False : .AllowUserToResizeRows = False : .AllowUserToOrderColumns = False
            .SelectionMode = DataGridViewSelectionMode.FullRowSelect : .BackgroundColor = Theme.Card : .GridColor = Color.FromArgb(234, 236, 241)
            .CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal : .EnableHeadersVisualStyles = False
            .ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None : .ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            .ColumnHeadersHeight = 32 : .RowTemplate.Height = 28 : .AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
            .ColumnHeadersDefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Color.FromArgb(236, 238, 243), .ForeColor = Theme.Muted, .SelectionBackColor = Color.FromArgb(236, 238, 243), .SelectionForeColor = Theme.Muted, .Padding = New Padding(4, 0, 0, 0)}
            .DefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Theme.Card, .ForeColor = Theme.Ink, .SelectionBackColor = Color.FromArgb(222, 238, 236), .SelectionForeColor = Theme.Ink, .Padding = New Padding(4, 0, 0, 0)}
            .Columns.Add(New DataGridViewCheckBoxColumn With {.HeaderText = "", .Width = 34, .AutoSizeMode = DataGridViewAutoSizeColumnMode.None, .Resizable = DataGridViewTriState.False})
            For Each c In {(T("Όνομα", "Name"), 38), (T("Στον φάκελο", "In the folder"), 19), (T("Στο ¤", "In the ¤"), 19), (T("Τι θα γίνει", "What will happen"), 24)}
                .Columns.Add(New DataGridViewTextBoxColumn With {.HeaderText = c.Item1, .FillWeight = c.Item2, .SortMode = DataGridViewColumnSortMode.NotSortable})
            Next
        End With
        AddHandler _grid.CellValueNeeded, AddressOf CellValue
        AddHandler _grid.CellFormatting, AddressOf CellLook
        AddHandler _grid.CellClick, Sub(s, e) If e.RowIndex >= 0 AndAlso e.ColumnIndex = 0 Then Toggle({e.RowIndex})
        AddHandler _grid.CellToolTipTextNeeded, Sub(s, e) If e.RowIndex >= 0 AndAlso e.RowIndex < _shown.Count AndAlso e.ColumnIndex = 1 Then e.ToolTipText = _shown(e.RowIndex).Rel
        AddHandler _grid.KeyDown, Sub(s, e)
                                      If e.KeyCode = Keys.Space Then
                                          Toggle(_grid.SelectedRows.Cast(Of DataGridViewRow).Select(Function(r) r.Index).ToArray())
                                          e.Handled = True
                                      End If
                                  End Sub
    End Sub

    ' ------------------------------------------------------------ list

    Private Function CanTick(i As CompareItem) As Boolean
        Return i.ActionFor(_dir, _delete.Checked) <> Act.None
    End Function

    Private Sub CellValue(sender As Object, e As DataGridViewCellValueEventArgs)
        If e.RowIndex >= _shown.Count Then Return
        Dim i = _shown(e.RowIndex)
        Select Case e.ColumnIndex
            Case 0 : e.Value = i.Checked AndAlso CanTick(i)
            Case 1 : e.Value = i.Rel & If(i.IsDir, "\", "")
            Case 2 : e.Value = Describe(i.InFolder, i)
            Case 3 : e.Value = Describe(i.InRar, i)
            Case 4 : e.Value = ActionText(i)
        End Select
    End Sub

    Private Shared Function Describe(x As Entry, i As CompareItem) As String
        If x Is Nothing Then Return If(i.IsDir AndAlso i.State = ItemState.Same, T("φάκελος", "folder"), "—")
        If x.IsDir Then Return T("φάκελος", "folder")
        Return Fmt.Size(x.Size) & "  ·  " & If(x.TimeUtc.Year < 1970, "?", x.TimeUtc.ToLocalTime().ToString(If(Lang.Greek, "dd/MM/yyyy HH:mm", "yyyy-MM-dd HH:mm"), Globalization.CultureInfo.InvariantCulture))
    End Function

    Private Function ActionText(i As CompareItem) As String
        Dim rar = _dir = Direction.FolderToRar
        If i.State = ItemState.Same Then Return T("Ίδιο", "Same")
        If i.State = ItemState.Conflict Then Return T("Δεν πειράζεται (δεν ταιριάζει)", "Left alone (doesn't match)")
        Dim a = i.ActionFor(_dir, _delete.Checked)
        If a = Act.None Then Return T("Μένει ως έχει", "Stays as it is")
        If Not i.Checked Then Return T("Παραλείπεται", "Skipped")
        Select Case a
            Case Act.Add : Return If(rar, T("Προσθήκη στο ¤", "Add to the ¤"), T("Αντιγραφή στον φάκελο", "Copy to the folder"))
            Case Act.Delete : Return If(rar, T("Διαγραφή από το ¤", "Delete from the ¤"), T("Διαγραφή από τον φάκελο", "Delete from the folder"))
            Case Else
                If i.OverwritesNewer(_dir) Then Return T("Αντικατάσταση με ΠΑΛΙΟΤΕΡΟ", "Replace with an OLDER one")
                Return If(rar, T("Αντικατάσταση στο ¤", "Replace in the ¤"), T("Αντικατάσταση στον φάκελο", "Replace in the folder"))
        End Select
    End Function

    Private Sub CellLook(sender As Object, e As DataGridViewCellFormattingEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= _shown.Count Then Return
        Dim i = _shown(e.RowIndex), a = i.ActionFor(_dir, _delete.Checked), c = Theme.Ink
        Dim off = a = Act.None OrElse Not i.Checked
        If e.ColumnIndex = 4 Then
            c = If(off, Theme.Muted, If(a = Act.Delete OrElse i.OverwritesNewer(_dir), Theme.Red, If(a = Act.Add, Theme.Teal, Theme.Blue)))
        ElseIf off OrElse (e.ColumnIndex = 2 AndAlso i.State = ItemState.NewerRar) OrElse (e.ColumnIndex = 3 AndAlso i.State = ItemState.NewerFolder) Then
            c = Theme.Muted
        End If
        e.CellStyle.ForeColor = c : e.CellStyle.SelectionForeColor = c
    End Sub

    Private Sub Toggle(rows As IEnumerable(Of Integer))
        If _cts IsNot Nothing Then Return
        Dim items = rows.Where(Function(r) r < _shown.Count).Select(Function(r) _shown(r)).Where(AddressOf CanTick).ToList()
        If items.Count = 0 Then Return
        Dim value = Not items(0).Checked
        For Each i In items : i.Checked = value : Next
        _grid.Invalidate() : Summary()
    End Sub

    Private Sub TickShown(value As Boolean)
        For Each i In _shown.Where(AddressOf CanTick) : i.Checked = value : Next
        _grid.Invalidate() : Summary()
    End Sub

    Private Shared Function Matches(i As CompareItem, filter As Integer) As Boolean
        Select Case filter
            Case 0 : Return i.State <> ItemState.Same
            Case 1 : Return i.State = ItemState.OnlyFolder
            Case 2 : Return i.State = ItemState.OnlyRar
            Case 3 : Return i.State = ItemState.NewerFolder OrElse i.State = ItemState.NewerRar OrElse i.State = ItemState.Differs OrElse i.State = ItemState.Conflict
            Case Else : Return i.State = ItemState.Same
        End Select
    End Function

    Private Sub ShowItems()
        If _filters.Count < 5 OrElse _sync Is Nothing Then Return
        Dim names = {T("Όλες οι διαφορές", "All differences"), T("Μόνο στον φάκελο", "Only in the folder"), T("Μόνο στο ¤", "Only in the ¤"), T("Διαφορετικά", "Different"), T("Ίδια", "Same")}
        For f = 0 To 4
            Dim k = f
            _filters(f).Text = names(f) & If(_res Is Nothing, "", "  " & _res.Items.Where(Function(i) Matches(i, k)).Count())
            _filters(f).Enabled = _res IsNot Nothing
        Next
        Dim filter = Math.Max(0, _filters.FindIndex(Function(r) r.Checked))
        _shown = If(_res Is Nothing, New List(Of CompareItem), _res.Items.Where(Function(i) Matches(i, filter)).ToList())
        If _grid.RowCount <> _shown.Count Then _grid.RowCount = 0 : _grid.RowCount = _shown.Count
        _grid.ClearSelection() : _grid.Invalidate()
        _empty.Visible = _shown.Count = 0
        If _res Is Nothing Then
            _empty.Text = T("Διάλεξε έναν φάκελο και ένα RAR, ZIP ή 7z και πάτα «Σύγκριση»." & vbCrLf & "Τίποτα δεν αλλάζει πριν πατήσεις «Συγχρονισμός».", "Choose a folder and a RAR, ZIP or 7z and press ""Compare""." & vbCrLf & "Nothing changes before you press ""Synchronize"".")
        ElseIf _res.Items.All(Function(i) i.State = ItemState.Same) AndAlso filter = 0 Then
            _empty.Text = If(_res.Items.Count = 0, T("Και οι δύο πλευρές είναι άδειες.", "Both sides are empty."), T("Ο φάκελος και το ¤ έχουν τα ίδια αρχεία.", "The folder and the ¤ have the same files."))
        Else
            _empty.Text = T("Κανένα εδώ.", "None here.")
        End If
        Summary()
    End Sub

    Private Sub Summary()
        If _cts IsNot Nothing Then Return
        Dim ro = If(_res IsNot Nothing AndAlso _dir = Direction.FolderToRar, _res.Archive.ReadOnlyReason, "")
        _note.Text = ro : _note.Visible = ro <> ""
        _all.Enabled = _shown.Any(AddressOf CanTick) : _none.Enabled = _all.Enabled
        _again.Enabled = _res IsNot Nothing AndAlso _res.Archive.Exists AndAlso _res.Archive.ReadOnlyReason = "" AndAlso _res.Archive.Entries.Any(Function(e) Not e.IsDir)
        If _res Is Nothing Then _status.Text = "" : _sync.Enabled = False : Return
        Dim plan = Engine.Chosen(_res, _dir, _delete.Checked)
        _sync.Enabled = plan.Count > 0 AndAlso ro = ""
        Dim parts As New List(Of String)
        If plan.Count = 0 Then
            parts.Add(If(_res.Items.All(Function(i) i.State = ItemState.Same), T("Όλα ίδια.", "Everything is the same."), T("Δεν υπάρχει κάτι να γίνει προς αυτή την κατεύθυνση.", "There is nothing to do in this direction.")))
        Else
            parts.Add(PlanText(plan))
        End If
        If _res.SkippedLinks > 0 Then parts.Add(T($"Παραλείφθηκαν {_res.SkippedLinks} σύνδεσμοι (links).", $"{_res.SkippedLinks} links were skipped."))
        If _res.Unreadable.Count > 0 Then parts.Add(T($"Δεν διαβάστηκαν: {_res.Unreadable.Count} ({_res.Unreadable(0)}).", $"Could not be read: {_res.Unreadable.Count} ({_res.Unreadable(0)})."))
        If _res.Unverified > 0 AndAlso _s.CheckContents Then parts.Add(T($"Σε {_res.Unverified} αρχεία συγκρίθηκαν μόνο μέγεθος και ημερομηνία.", $"For {_res.Unverified} files only size and date were compared."))
        _status.Text = String.Join("  ", parts)
    End Sub

    Private Function PlanText(plan As List(Of (Item As CompareItem, What As Act))) As String
        Dim n = Function(a As Act) plan.Where(Function(p) p.What = a AndAlso Not p.Item.IsDir).Count()
        Dim bits As New List(Of String)
        If n(Act.Add) > 0 Then bits.Add(T("νέα: ", "new: ") & n(Act.Add))
        If n(Act.Replace) > 0 Then bits.Add(T("αντικαταστάσεις: ", "replacements: ") & n(Act.Replace))
        If n(Act.Delete) > 0 Then bits.Add(T("διαγραφές: ", "deletions: ") & n(Act.Delete))
        Dim dirs = plan.Where(Function(p) p.Item.IsDir).Count()
        If dirs > 0 Then bits.Add(T("φάκελοι: ", "folders: ") & dirs)
        Dim bytes = plan.Where(Function(p) p.What <> Act.Delete).Sum(Function(p) If(_dir = Direction.FolderToRar, p.Item.InFolder, p.Item.InRar).Size)
        Return T("Θα γίνουν: ", "To do: ") & String.Join(", ", bits) & If(bytes > 0, "  (" & Fmt.Size(bytes) & ")", "")
    End Function

    ' ------------------------------------------------------------ choosing

    ''' <summary>Puts the kind of archive (RAR, ZIP, 7z) in the texts around the window.</summary>
    Private Sub Retitle()
        Lang.ArchiveName = ArchiveTool.KindName(ArchiveTool.KindByName(_rar.Text.Trim().Trim(""""c)))
        _toRar.Text = T("Φάκελος  →  ¤", "Folder  →  ¤") : _toFolder.Text = T("¤  →  Φάκελος", "¤  →  Folder")
        _grid.Columns(3).HeaderText = T("Στο ¤", "In the ¤")
        DeleteText()
    End Sub

    ''' <summary>0-5, or -1 for "like the archive".</summary>
    Private ReadOnly Property Level As Integer
        Get
            Return _level.SelectedIndex - 1
        End Get
    End Property

    Private Shared Function LevelName(n As Integer) As String
        Return If(Lang.Greek, {"Χωρίς συμπίεση", "Πολύ γρήγορη", "Γρήγορη", "Κανονική", "Καλή", "Μέγιστη"}, {"No compression", "Fastest", "Fast", "Normal", "Good", "Best"})(n)
    End Function

    Private Sub FillLevels()
        Dim auto = T("Αυτόματα", "Automatic"), keep = Math.Max(0, _level.SelectedIndex)
        If _res IsNot Nothing Then
            Dim how = Engine.PackingOf(_res.Archive, _res.Folder, _res.Items, -1)
            auto = If(how.Known, T("Όπως είναι: ", "As it is: "), T("Αυτόματα: ", "Automatic: ")) & LevelName(how.Level)
        End If
        _level.Items.Clear()
        _level.Items.Add(auto)
        For i = 0 To 5 : _level.Items.Add(LevelName(i)) : Next
        _level.SelectedIndex = keep
    End Sub

    Private Sub DirectionTexts()
        DeleteText()
        _delete.Checked = False ' ticked for one side must not count for the other
    End Sub

    Private Sub DeleteText()
        _delete.Text = If(_dir = Direction.FolderToRar, T("Διαγραφή από το ¤ όσων δεν υπάρχουν στον φάκελο", "Delete from the ¤ what is not in the folder"),
                          T("Διαγραφή από τον φάκελο όσων δεν υπάρχουν στο ¤", "Delete from the folder what is not in the ¤"))
    End Sub

    Private Sub Forget()
        If _filling OrElse _cts IsNot Nothing Then Return
        _password = "" : _inside.Items.Clear() : _inside.Enabled = False
        Retitle()
        _level.SelectedIndex = 0
        Dim saved = _s.Pairs.FirstOrDefault(Function(p) p.Folder.Equals(_folder.Text, StringComparison.OrdinalIgnoreCase) AndAlso p.Rar.Equals(_rar.Text, StringComparison.OrdinalIgnoreCase))
        If saved IsNot Nothing Then _level.SelectedIndex = Math.Clamp(saved.Level + 1, 0, 6)
        _res = Nothing
        FillLevels()
        ShowItems()
    End Sub

    Private Sub FillRecent()
        Dim a = _folder.Text, b = _rar.Text
        _folder.Items.Clear() : _rar.Items.Clear()
        _folder.Items.AddRange(_s.Pairs.Select(Function(p) p.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Cast(Of Object).ToArray())
        _rar.Items.AddRange(_s.Pairs.Select(Function(p) p.Rar).Distinct(StringComparer.OrdinalIgnoreCase).Cast(Of Object).ToArray())
        _folder.Text = a : _rar.Text = b
    End Sub

    Private Sub PickPair(from As ComboBox, other As ComboBox, key As Func(Of Pair, String), value As Func(Of Pair, String))
        Dim hit = _s.Pairs.FirstOrDefault(Function(p) key(p).Equals(CStr(from.SelectedItem), StringComparison.OrdinalIgnoreCase))
        If hit IsNot Nothing Then other.Text = value(hit)
    End Sub

    Private Sub PickFolder(sender As Object, e As EventArgs)
        Using d As New FolderBrowserDialog With {.UseDescriptionForTitle = True, .Description = T("Διάλεξε φάκελο", "Choose a folder")}
            If Directory.Exists(_folder.Text) Then d.SelectedPath = _folder.Text
            If d.ShowDialog(Me) = DialogResult.OK Then _folder.Text = d.SelectedPath
        End Using
    End Sub

    Private Sub PickRar(sender As Object, e As EventArgs)
        Using d As New OpenFileDialog With {.Title = T("Διάλεξε RAR, ZIP ή 7z, ή γράψε όνομα για νέο", "Choose a RAR, ZIP or 7z, or type a name for a new one"), .CheckFileExists = False, .DefaultExt = "rar",
                                            .Filter = "RAR, ZIP, 7z|*.rar;*.zip;*.7z;*.cbr;*.cbz;*.cb7;*.7z.001;*.zip.001|" & T("Όλα", "All") & "|*.*"}
            If d.ShowDialog(Me) = DialogResult.OK Then _rar.Text = d.FileName
        End Using
    End Sub

    Protected Overrides Sub OnDragEnter(e As DragEventArgs)
        If _cts Is Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
        MyBase.OnDragEnter(e)
    End Sub
    Protected Overrides Sub OnDragDrop(e As DragEventArgs)
        If _cts Is Nothing Then
            For Each f In If(TryCast(e.Data.GetData(DataFormats.FileDrop), String()), {})
                If Directory.Exists(f) Then _folder.Text = f Else _rar.Text = f
            Next
        End If
        MyBase.OnDragDrop(e)
    End Sub

    Private Async Sub OpenList(sender As Object, e As EventArgs)
        Dim pick As Job
        Using f = MakeList()
            f.ShowDialog(Me)
            pick = f.OpenJob
        End Using
        Retitle()
        If pick Is Nothing Then
            If _res IsNot Nothing Then Await CompareNow(_res.Prefix) ' the list may have changed what is shown here
            Return
        End If
        _folder.Text = pick.Folder : _rar.Text = pick.Archive
        _toRar.Checked = pick.ToArchive : _toFolder.Checked = Not pick.ToArchive
        Await CompareNow(Nothing)
        If _res IsNot Nothing Then _delete.Checked = pick.DeleteExtra
    End Sub

    Private Function MakeList() As ListForm
        Return New ListForm(_s, _engine, Function(kinds, owner) Not kinds.Contains(ArchiveKind.Rar) OrElse RarAllowed(ArchiveKind.Rar),
                            Sub(kinds, ct, p)
                                If kinds.Any(Function(k) k <> ArchiveKind.Rar) Then _store.GetSeven(ct, p)
                                If kinds.Contains(ArchiveKind.Rar) AndAlso RarPath() = "" Then _store.GetRar(ct, p)
                            End Sub)
    End Function

    Private Async Sub OpenSettings(sender As Object, e As EventArgs)
        Dim check = False
        Dim before = Lang.Greek
        Using d As New SettingsDialog(_s, WinRar.Find(_s.RarExe))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            check = d.CheckNow
        End Using
        _rarTool = Nothing
        If (_s.Language = "el") <> before Then RestartWanted = True : Close() : Return
        If check Then Await LookForUpdate(True)
    End Sub

    ' ------------------------------------------------------------ work

    ''' <summary>WinRAR of this computer if there is one, else the portable one in tools.</summary>
    Private Function RarPath() As String
        Dim exe = WinRar.Find(_s.RarExe)
        Return If(exe <> "", exe, If(File.Exists(_store.RarExe), _store.RarExe, ""))
    End Function

    Private Function ToolFor(kind As ArchiveKind) As ArchiveTool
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

    ''' <summary>Runs work in the background; asks for the password as many times as needed.</summary>
    Private Async Function Busy(work As Action(Of CancellationToken, Action(Of ProgressInfo))) As Task(Of Boolean)
        Do
            Dim ask As PasswordNeededException = Nothing
            _cts = New CancellationTokenSource()
            Dim last = 0L, lastText = ""
            Dim ui As New Progress(Of ProgressInfo)(Sub(p)
                                                        If _cts Is Nothing Then Return
                                                        _last = p : _lastAt = Environment.TickCount64
                                                        ShowProgress()
                                                    End Sub)
            Dim report As Action(Of ProgressInfo) = Sub(p)
                                                        If p.Text = lastText AndAlso Environment.TickCount64 - last < 80 Then Return
                                                        last = Environment.TickCount64 : lastText = p.Text
                                                        DirectCast(ui, IProgress(Of ProgressInfo)).Report(p)
                                                    End Sub
            SetBusy(True)
            Try
                Await Task.Run(Sub() work(_cts.Token, report))
                Return True
            Catch ex As OperationCanceledException
                _status.Text = T("Σταμάτησε. Δεν άλλαξε τίποτα.", "Stopped. Nothing was changed.")
                Return False
            Catch ex As PasswordNeededException
                ask = ex
            Catch ex As Exception When TypeOf ex Is SyncException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
                Warn(ex.Message)
                Return False
            Finally
                _cts.Dispose() : _cts = Nothing
                SetBusy(False)
            End Try
            Using d As New PasswordDialog(ask.WasWrong)
                If d.ShowDialog(Me) <> DialogResult.OK OrElse d.Password = "" Then Return False
                _password = d.Password
            End Using
        Loop
    End Function

    ''' <summary>Text, percent and time left. Runs on a timer too, so the time goes on between two reports.</summary>
    Private Sub ShowProgress() Handles _clock.Tick
        If _cts Is Nothing OrElse _last Is Nothing Then Return
        Dim t1 = _last.Text
        If _last.Percent >= 0 Then t1 &= "  " & CInt(Math.Floor(_last.Percent)) & "%"
        If _last.SecondsLeft >= 0 Then t1 &= "  ·  " & T("απομένουν ", "") & Fmt.About(Math.Max(0, _last.SecondsLeft - (Environment.TickCount64 - _lastAt) / 1000)) & T("", " left")
        Dim spent = (Environment.TickCount64 - _startAt) \ 1000
        If spent >= 3 Then t1 &= "  ·  " & T("πέρασαν ", "elapsed ") & Fmt.Clock(spent)
        _status.Text = t1
        _bar.Percent = _last.Percent
    End Sub

    Private Sub SetBusy(on1 As Boolean)
        _last = Nothing : _startAt = Environment.TickCount64 : _clock.Enabled = on1
        For k = 0 To 3
            If _work.Controls(k) IsNot _note Then _work.Controls(k).Enabled = Not on1
        Next
        _bar.Visible = on1 : _bar.Percent = -1
        _again.Visible = Not on1
        _cancel.Visible = on1 : _cancel.Enabled = True
        If on1 Then _sync.Enabled = False Else Summary()
    End Sub

    Private Async Function CompareNow(prefix As String) As Task
        Dim f = _folder.Text.Trim().Trim(""""c), r = _rar.Text.Trim().Trim(""""c)
        If f = "" OrElse r = "" Then Warn(T("Διάλεξε πρώτα έναν φάκελο και ένα συμπιεσμένο αρχείο.", "Choose a folder and an archive first.")) : Return
        If Not Path.IsPathFullyQualified(f) OrElse Not Path.IsPathFullyQualified(r) Then Warn(T("Χρειάζεται ολόκληρη η διαδρομή, π.χ. D:\Αρχεία.", "The full path is needed, e.g. D:\Files.")) : Return
        If Directory.Exists(r) Then Warn(T("Στο δεύτερο πεδίο χρειάζεται συμπιεσμένο αρχείο, όχι φάκελος.", "The second box needs an archive, not a folder.")) : Return
        If Not File.Exists(r) AndAlso Not ArchiveTool.KindByName(r).HasValue Then Warn(T("Το όνομα του νέου αρχείου πρέπει να τελειώνει σε .rar, .zip ή .7z.", "The name of a new archive must end in .rar, .zip or .7z.")) : Return
        Dim res As CompareResult = Nothing, deep = _deep.Checked, kind As ArchiveKind?
        Try
            kind = ArchiveTool.KindOf(r)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Warn(ex.Message) : Return
        End Try
        If Not RarAllowed(kind) Then Return
        If kind.HasValue Then Lang.ArchiveName = ArchiveTool.KindName(kind)
        If Not Await Busy(Sub(ct, rep)
                              If kind.HasValue AndAlso kind.Value <> ArchiveKind.Rar Then _store.GetSeven(ct, rep)
                              If kind.HasValue AndAlso kind.Value = ArchiveKind.Rar AndAlso RarPath() = "" Then _store.GetRar(ct, rep)
                              res = _engine.Compare(f, r, _password, prefix, deep, ct, rep)
                          End Sub) Then Return
        _filling = True
        _s.Remember(f, r, Level) : FillRecent()
        _folder.Text = f : _rar.Text = r
        _inside.Items.Clear()
        _inside.Items.Add(T("(αρχή του αρχείου)", "(top of the archive)"))
        For Each t1 In Engine.TopFolders(res.Archive) : _inside.Items.Add(t1) : Next
        _inside.SelectedIndex = Math.Max(0, Enumerable.Range(1, _inside.Items.Count - 1).FirstOrDefault(Function(k) CStr(_inside.Items(k)).Equals(res.Prefix, StringComparison.OrdinalIgnoreCase)))
        _inside.Enabled = _inside.Items.Count > 1
        _res = res
        FillLevels()
        _filling = False
        _filters(0).Checked = True
        ShowItems()
    End Function

    Private Async Function RecompressNow() As Task
        If _res Is Nothing Then Return
        Dim arc = _res.Archive, start = Engine.PackingOf(arc, _res.Folder, _res.Items, Level).Level, level1 As Integer
        Using d As New RecompressDialog(Enumerable.Range(0, 6).Select(Function(n) LevelName(n)), start, New FileInfo(arc.FilePath).Length, arc.FilePath,
                                        Function(n)
                                            Dim f = _engine.ForecastRecompress(arc, n)
                                            Return T("Χρόνος: ", "Time: ") & Fmt.About(f.Seconds) & If(f.Rough, T(" (χοντρική εκτίμηση την πρώτη φορά)", " (a rough guess the first time)"), "")
                                        End Function, Not RecycleBin.Has(arc.FilePath))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
            level1 = d.Level
        End Using
        Await RecompressWith(level1)
    End Function

    Private Async Function RecompressWith(level1 As Integer) As Task(Of Boolean)
        Dim out As (OldSize As Long, NewSize As Long, Problems As List(Of String)) = Nothing, arc = _res.Archive, prefix = _res.Prefix
        If Not Await Busy(Sub(ct, p) out = _engine.Recompress(arc, level1, _password, ct, p)) Then Return False
        _level.SelectedIndex = level1 + 1 ' new files should follow the same level
        Await CompareNow(prefix)
        _status.Text = T("Έγινε. Μέγεθος πριν: ", "Done. Size before: ") & Fmt.Size(out.OldSize) & T(", τώρα: ", ", now: ") & Fmt.Size(out.NewSize) & "."
        If out.Problems.Count > 0 Then Warn(String.Join(vbCrLf, out.Problems))
        Return True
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
        If Not Await Busy(Sub(ct, p)
                              p(New ProgressInfo With {.Text = T("Κατεβάζω τη νέα έκδοση…", "Downloading the new version…")})
                              Try
                                  Updater.DownloadAsync(info).GetAwaiter().GetResult()
                              Catch ex As Exception When TypeOf ex IsNot SyncException
                                  Throw New SyncException(T("Η ενημέρωση δεν έγινε: ", "The update failed: ") & ex.Message)
                              End Try
                          End Sub) Then Return
        If Updater.Pending Then Close()
    End Function

    ' ------------------------------------------------------------ automatic test

    ''' <summary>Set by --selftest: works through all formats with made-up files, writes pictures and a report there, and closes.</summary>
    Public Property TestFolder As String = ""

    Private Sub Shot(name As String)
        Refresh()
        Using b As New Bitmap(Width, Height)
            DrawToBitmap(b, New Rectangle(0, 0, Width, Height))
            b.Save(Path.Combine(TestFolder, name & ".png"))
        End Using
    End Sub

    Private Async Function SelfTest(out As String) As Task
        Dim log As New List(Of String), bad = 0
        Dim check = Sub(what As String, ok As Boolean)
                        log.Add(If(ok, "ok    ", "FAIL  ") & what)
                        If Not ok Then bad += 1
                    End Sub
        Try
            Directory.CreateDirectory(out)
            For Each kind In {".7z", ".zip", ".rar"}
                Dim root = Path.Combine(Path.GetTempPath(), "PackTwin-test"), folder = Path.Combine(root, T("Έγγραφα", "Documents")), arc = folder & kind
                If Directory.Exists(root) Then Directory.Delete(root, True)
                Directory.CreateDirectory(Path.Combine(folder, T("Συνταγές", "Recipes")))
                Dim report1 = Path.Combine(folder, T("Αναφορά 2026.csv", "Report 2026.csv")), cake = Path.Combine(folder, T("Συνταγές", "Recipes"), T("βασιλόπιτα.txt", "cake.txt")), notes = Path.Combine(folder, T("ιδέες.txt", "ideas.txt"))
                File.WriteAllLines(report1, Enumerable.Range(1, 200000).Select(Function(n) n & ";" & n * 7))
                File.WriteAllText(cake, "1") : File.WriteAllText(notes, "2")
                For Each f In {report1, cake, notes} : File.SetLastWriteTime(f, New Date(2026, 7, 1, 10, 0, 0)) : Next
                _folder.Text = folder : _rar.Text = arc
                _toRar.Checked = True
                Await CompareNow(Nothing)
                Dim rep = Await RunPlan(Direction.FolderToRar, False)
                check(kind & " new archive", File.Exists(arc) AndAlso rep.Added = 3 AndAlso rep.Problems.Count = 0)
                Await CompareNow(Nothing)
                check(kind & " all the same", _res.Items.All(Function(x) x.State = ItemState.Same))
                File.Delete(cake) : File.WriteAllText(notes, "changed") : File.WriteAllText(Path.Combine(folder, T("Λίστα δώρων.txt", "Gifts.txt")), "new")
                Await CompareNow(Nothing)
                Shot("window" & kind.Replace("."c, "-"c))
                rep = Await RunPlan(Direction.FolderToRar, True)
                check(kind & " add, replace, delete", rep.Added = 1 AndAlso rep.Replaced = 1 AndAlso rep.Deleted = 1 AndAlso rep.Problems.Count = 0)
                check(kind & " old archive went to the Recycle Bin", Directory.GetFiles(root).Length = 1)
                Await CompareNow(Nothing)
                check(kind & " compress again", Await RecompressWith(5))
                check(kind & " same after compressing again", _res.Items.All(Function(x) x.State = ItemState.Same) AndAlso Directory.GetFileSystemEntries(root).Length = 2)
                If kind <> ".7z" Then check(kind & " level is written in it", Engine.PackingOf(_res.Archive, folder, _res.Items, -1).Level = 5)
                File.Delete(report1) : File.WriteAllText(Path.Combine(folder, "extra.txt"), "e")
                _toFolder.Checked = True
                Await CompareNow(Nothing)
                rep = Await RunPlan(Direction.RarToFolder, True)
                check(kind & " back to the folder", rep.Added = 1 AndAlso rep.Deleted = 1 AndAlso rep.Problems.Count = 0 AndAlso New FileInfo(report1).Length > 2000000)
            Next
            ' The list: one folder with three archives, one of them damaged; the other two must still be done.
            Dim base = Path.Combine(Path.GetTempPath(), "PackTwin-test")
            If Directory.Exists(base) Then Directory.Delete(base, True)
            _s.Jobs.Clear()
            For Each title1 In {T("Φωτογραφίες", "Photos"), T("Μουσική", "Music"), T("Εργασίες", "Work")}
                Directory.CreateDirectory(Path.Combine(base, title1))
                For n = 1 To 3 : File.WriteAllText(Path.Combine(base, title1, title1 & " " & n & ".txt"), New String("x"c, n * 40000)) : Next
            Next
            File.WriteAllText(Path.Combine(base, T("Εργασίες", "Work") & ".7z"), "not an archive")
            For Each d1 In Directory.GetDirectories(base) : _s.Jobs.Add(Job.FromFolder(d1)) : Next
            Dim asRar = _s.Jobs.Single(Function(j) Path.GetFileName(j.Folder) = T("Φωτογραφίες", "Photos"))
            asRar.Archive = Path.ChangeExtension(asRar.Archive, ".rar")
            Using f = MakeList()
                f.Show(Me)
                check("list compared", Await f.CompareAll())
                f.Refresh()
                Using b As New Bitmap(f.Width, f.Height)
                    f.DrawToBitmap(b, New Rectangle(0, 0, f.Width, f.Height)) : b.Save(Path.Combine(out, "list.png"))
                End Using
                Await f.SyncAll(False)
                check("list done: " & String.Join(" | ", _s.Jobs.Select(Function(j) j.Status.ToString() & " " & j.Message)), _s.Jobs.Where(Function(j) j.Status = JobStatus.Done).Count() = 2 AndAlso _s.Jobs.Where(Function(j) j.Status = JobStatus.Failed).Count() = 1)
                Await f.CompareAll()
                check("list is the same afterwards", _s.Jobs.Where(Function(j) j.Status = JobStatus.Same).Count() = 2)
                f.Close()
            End Using
            Using d As New SettingsDialog(_s, WinRar.Find(""))
                d.Show(Me) : d.Refresh()
                Using b As New Bitmap(d.Width, d.Height)
                    d.DrawToBitmap(b, New Rectangle(0, 0, d.Width, d.Height)) : b.Save(Path.Combine(out, "settings.png"))
                End Using
            End Using
        Catch ex As Exception
            check("stopped: " & ex.ToString(), False)
        End Try
        File.WriteAllLines(Path.Combine(out, "selftest.txt"), log.Append(If(bad = 0, "ALL OK", bad & " FAILED")))
    End Function

    Private Async Function RunPlan(dir As Direction, del As Boolean) As Task(Of SyncReport)
        Dim rep As New SyncReport(), res = _res
        If del Then _delete.Checked = True
        Await Busy(Sub(ct, p) rep = _engine.Sync(res, dir, del, "", True, ct, p))
        Return rep
    End Function

    Private Async Function SyncNow() As Task
        If _res Is Nothing Then Return
        Dim plan = Engine.Chosen(_res, _dir, _delete.Checked)
        If plan.Count = 0 Then Return
        Dim lines As New List(Of (Text As String, Warn As Boolean))
        lines.Add((If(_dir = Direction.FolderToRar, T("Θα αλλάξει το ¤:  ", "The ¤ will change:  ") & _res.Archive.FilePath, T("Θα αλλάξει ο φάκελος:  ", "The folder will change:  ") & _res.Folder), False))
        lines.Add((PlanText(plan), False))
        Dim older = plan.Where(Function(p) p.Item.OverwritesNewer(_dir)).Count(), dels = plan.Where(Function(p) p.What = Act.Delete).Count()
        If older > 0 Then lines.Add((T($"Προσοχή! Νεότερα αρχεία που θα αντικατασταθούν από παλιότερα: {older}", $"Careful! Newer files that will be replaced by older ones: {older}"), True))
        If dels > 0 Then lines.Add((T("Διαγράφονται όσα δεν υπάρχουν στην άλλη πλευρά.", "What is not on the other side will be deleted."), True))
        If _dir = Direction.FolderToRar AndAlso plan.Any(Function(p) p.What <> Act.Delete) Then
            Dim how = Engine.PackingOf(_res.Archive, _res.Folder, _res.Items, Level)
            lines.Add((T("Συμπίεση: ", "Compression: ") & LevelName(how.Level) & If(Level < 0 AndAlso how.Known, T(", όπως έχει ήδη το αρχείο", ", as the archive already has"), ""), False))
        End If
        Dim time1 = _engine.Forecast(_res, _dir, _delete.Checked, _s.TestAfter, Level)
        lines.Add((T("Χρόνος: ", "Time: ") & Fmt.About(time1.Seconds) & If(time1.Rough, T(" (χοντρική εκτίμηση την πρώτη φορά· μετά μαθαίνει την ταχύτητα του υπολογιστή)", " (a rough guess the first time; later it learns this computer's speed)"), ""), False))
        Dim target = If(_dir = Direction.FolderToRar, _res.Archive.FilePath, _res.Folder)
        If _res.Archive.Exists AndAlso (_dir = Direction.FolderToRar OrElse plan.Any(Function(p) p.What <> Act.Add)) Then
            If RecycleBin.Has(target) Then
                lines.Add((If(_dir = Direction.FolderToRar, T("Το σημερινό ¤ θα πάει στον Κάδο Ανακύκλωσης.", "The current ¤ goes to the Recycle Bin."), T("Όσα αρχεία φύγουν θα πάνε στον Κάδο Ανακύκλωσης.", "Files that go away are sent to the Recycle Bin.")), False))
            Else
                lines.Add((T("Αυτός ο δίσκος ίσως δεν έχει Κάδο Ανακύκλωσης: ό,τι αντικατασταθεί ή διαγραφεί μπορεί να χαθεί οριστικά.", "This drive may have no Recycle Bin: what is replaced or deleted can be lost for good."), True))
            End If
        End If
        Using d As New ConfirmDialog(T("Συγχρονισμός", "Synchronize"), lines, T("Συγχρονισμός", "Synchronize"))
            If d.ShowDialog(Me) <> DialogResult.OK Then Return
        End Using
        Dim rep As SyncReport = Nothing, dir = _dir, del = _delete.Checked, res = _res, lev = Level
        Dim ok = Await Busy(Sub(ct, p) rep = _engine.Sync(res, dir, del, _password, _s.TestAfter, ct, p, lev))
        If Not ok Then Return
        Await CompareNow(res.Prefix)
        _status.Text = T("Έγινε. ", "Done. ") & T($"Νέα αρχεία: {rep.Added}, αντικαταστάσεις: {rep.Replaced}, διαγραφές: {rep.Deleted}.", $"New files: {rep.Added}, replaced: {rep.Replaced}, deleted: {rep.Deleted}.")
        If rep.Problems.Count > 0 Then
            Warn(T($"Δεν έγιναν όλα ({rep.Problems.Count}):", $"Not everything was done ({rep.Problems.Count}):") & vbCrLf & vbCrLf & String.Join(vbCrLf, rep.Problems.Take(12)) & If(rep.Problems.Count > 12, vbCrLf & "…", ""))
        End If
    End Function

    Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
        If _cts IsNot Nothing Then
            e.Cancel = True
            Warn(T("Τρέχει μια εργασία. Πάτα πρώτα «Διακοπή».", "Work is in progress. Press ""Stop"" first."))
        Else
            _s.Save()
        End If
        MyBase.OnFormClosing(e)
    End Sub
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
            Return 0
        Catch ex As SyncException
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "get-tools.txt"), ex.Message)
            Return 1
        End Try
    End Function
End Module
