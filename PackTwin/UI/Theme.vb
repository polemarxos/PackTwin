Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms

Public Module Theme
    Public ReadOnly Back As Color = Color.FromArgb(244, 245, 248)
    Public ReadOnly Card As Color = Color.White
    Public ReadOnly Line As Color = Color.FromArgb(214, 217, 226)
    Public ReadOnly Ink As Color = Color.FromArgb(32, 34, 48)
    Public ReadOnly Muted As Color = Color.FromArgb(96, 100, 120)
    Public ReadOnly Amber As Color = Color.FromArgb(214, 142, 28)
    Public ReadOnly Packed As Color = Color.FromArgb(36, 104, 200)
    Public ReadOnly Teal As Color = Color.FromArgb(14, 118, 106)
    Public ReadOnly Red As Color = Color.FromArgb(186, 44, 44)
    Public ReadOnly Blue As Color = Color.FromArgb(30, 92, 180)

    Public Function MakeButton(text As String, Optional primary As Boolean = False) As Button
        Dim b As New Button With {.Text = text, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlatStyle = FlatStyle.Flat,
            .Padding = New Padding(10, 4, 10, 4), .Margin = New Padding(4), .BackColor = If(primary, Teal, Card), .ForeColor = If(primary, Color.White, Ink),
            .UseVisualStyleBackColor = False, .Cursor = Cursors.Hand, .Anchor = AnchorStyles.None, .UseMnemonic = False}
        b.FlatAppearance.BorderColor = If(primary, Teal, Line)
        AddHandler b.EnabledChanged, Sub() b.BackColor = If(primary, If(b.Enabled, Teal, Color.FromArgb(200, 206, 212)), Card)
        Return b
    End Function

    ''' <summary>The look of both lists.</summary>
    Public Sub StyleGrid(g As DataGridView)
        Dim head = Color.FromArgb(236, 238, 243)
        g.Dock = DockStyle.Fill : g.ReadOnly = True : g.RowHeadersVisible = False : g.BorderStyle = BorderStyle.None : g.VirtualMode = True
        g.AllowUserToAddRows = False : g.AllowUserToDeleteRows = False : g.AllowUserToResizeRows = False
        g.SelectionMode = DataGridViewSelectionMode.FullRowSelect : g.BackgroundColor = Card : g.GridColor = Color.FromArgb(234, 236, 241)
        g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal : g.EnableHeadersVisualStyles = False
        g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None : g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
        g.ColumnHeadersHeight = 30 : g.RowTemplate.Height = 28 : g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        g.ColumnHeadersDefaultCellStyle = New DataGridViewCellStyle With {.BackColor = head, .ForeColor = Muted, .SelectionBackColor = head, .SelectionForeColor = Muted, .Padding = New Padding(4, 0, 0, 0)}
        g.DefaultCellStyle = New DataGridViewCellStyle With {.BackColor = Card, .ForeColor = Ink, .SelectionBackColor = Color.FromArgb(222, 238, 236), .SelectionForeColor = Ink, .Padding = New Padding(4, 0, 0, 0)}
    End Sub

    ''' <summary>A button that stays pressed, one of a group.</summary>
    Public Function MakeToggle(text As String) As RadioButton
        Dim r As New RadioButton With {.Text = text, .Appearance = Appearance.Button, .AutoSize = True, .FlatStyle = FlatStyle.Flat,
            .Padding = New Padding(8, 3, 8, 3), .Margin = New Padding(0, 4, 6, 4), .BackColor = Card, .ForeColor = Ink, .Cursor = Cursors.Hand,
            .TextAlign = ContentAlignment.MiddleCenter, .UseVisualStyleBackColor = False, .UseMnemonic = False}
        r.FlatAppearance.BorderColor = Line
        r.FlatAppearance.CheckedBackColor = Ink
        AddHandler r.CheckedChanged, Sub()
                                         r.ForeColor = If(r.Checked, Color.White, Ink)
                                         r.BackColor = If(r.Checked, Ink, Card)
                                     End Sub
        AddHandler r.EnabledChanged, Sub() r.FlatAppearance.CheckedBackColor = If(r.Enabled, Ink, Line)
        Return r
    End Function
End Module

Public Class SmoothGrid
    Inherits DataGridView
    Public Sub New()
        DoubleBuffered = True
    End Sub
End Class

Public Class ThinBar
    Inherits Control
    Private _p As Double = -1
    Private _phase As Integer
    Private WithEvents _t As New Timer With {.Interval = 40}
    Public Sub New()
        SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.UserPaint, True)
    End Sub
    ''' <summary>0-100, or -1 for "working".</summary>
    Public Property Percent As Double
        Get
            Return _p
        End Get
        Set(value As Double)
            _p = value
            _t.Enabled = value < 0 AndAlso Visible
            Invalidate()
        End Set
    End Property
    Private Sub Tick(sender As Object, e As EventArgs) Handles _t.Tick
        _phase = (_phase + 3) Mod 130
        If Not Visible Then _t.Stop()
        Invalidate()
    End Sub
    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        e.Graphics.Clear(Theme.Line)
        Using b As New SolidBrush(Theme.Teal)
            If _p >= 0 Then e.Graphics.FillRectangle(b, 0, 0, CInt(Width * _p / 100), Height) Else e.Graphics.FillRectangle(b, Width * (_phase - 30) \ 100, 0, Width * 30 \ 100, Height)
        End Using
    End Sub
End Class
