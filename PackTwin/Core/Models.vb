Imports System.IO

Public Module Lang
    Public Property Greek As Boolean = True
    ''' <summary>RAR, ZIP or 7z; "" while no file is chosen.</summary>
    Public Property ArchiveName As String = ""

    ''' <summary>"¤" in a text stands for the kind of archive.</summary>
    Public Function T(el As String, en As String) As String
        Return If(Greek, el.Replace("¤", If(ArchiveName = "", "συμπιεσμένο", ArchiveName)), en.Replace("¤", If(ArchiveName = "", "archive", ArchiveName)))
    End Function
End Module

''' <summary>An error whose text is meant for the user.</summary>
Public Class SyncException
    Inherits Exception
    Public Sub New(message As String)
        MyBase.New(message)
    End Sub
End Class

Public Class PasswordNeededException
    Inherits SyncException
    Public ReadOnly Property WasWrong As Boolean
    Public Sub New(wasWrong As Boolean)
        MyBase.New(T("Το ¤ ζητά κωδικό.", "The ¤ needs a password."))
        Me.WasWrong = wasWrong
    End Sub
End Class

''' <summary>One file or folder, on either side. Rel always uses "\".</summary>
Public Class Entry
    Public Property Rel As String = ""
    Public Property IsDir As Boolean
    Public Property Size As Long
    Public Property TimeUtc As Date
    ''' <summary>The night the clocks go back, an hour in the list can mean two moments. This is the other one.</summary>
    Public Property OtherTimeUtc As Date
    Public Property Crc As UInteger?
    Public Property Encrypted As Boolean
    ''' <summary>Links and other things that are shown nowhere and never touched.</summary>
    Public Property IsSpecial As Boolean
    Public Property Target As String = ""
    ''' <summary>Compression level as written in the archive: 0 = stored … 5 = best, -1 = not written.</summary>
    Public Property Level As Integer = -1
    ''' <summary>7z and ZIP: Deflate, LZMA2, …</summary>
    Public Property Method As String = ""
    Public Property DictBytes As Long
    ''' <summary>7z: files with the same number are compressed as one piece.</summary>
    Public Property Block As Integer
End Class

Public Enum ArchiveKind
    Rar
    Zip
    SevenZip
    Omni
End Enum

Public Class ArchiveInfo
    Public Property Kind As ArchiveKind
    Public Property IsSolid As Boolean
    Public Property HasRecovery As Boolean
    ''' <summary>Level that PackTwin wrote in a ZIP's comment, or -1.</summary>
    Public Property SavedLevel As Integer = -1
    ''' <summary>ZIP: how its files are encrypted (AES256 or ZipCrypto).</summary>
    Public Property ZipCrypto As Boolean
    Public Property FilePath As String = ""
    Public Property Exists As Boolean
    Public Property IsRar As Boolean
    Public Property IsVolume As Boolean
    Public Property IsLocked As Boolean
    Public Property HeadersEncrypted As Boolean
    Public Property AnyEncrypted As Boolean
    Public Property Stamp As String = ""
    Public Property Entries As New List(Of Entry)

    Public ReadOnly Property ReadOnlyReason As String
        Get
            If IsVolume Then Return T("Το ¤ είναι σε πολλά μέρη (part1, part2…). Τέτοιο αρχείο δεν αλλάζει, μπορείς μόνο να αντιγράψεις από αυτό προς τον φάκελο.",
                                      "This ¤ is split into parts (part1, part2…). It can't be changed, only copied from it to the folder.")
            If IsLocked Then Return T("Το ¤ είναι κλειδωμένο («Lock») και δεν αλλάζει. Μπορείς μόνο να αντιγράψεις προς τον φάκελο.",
                                      "This ¤ is locked and can't be changed. You can only copy from it to the folder.")
            Return ""
        End Get
    End Property
End Class

Public Enum ItemState
    Same
    OnlyFolder
    OnlyRar
    NewerFolder
    NewerRar
    Differs
    Conflict
End Enum

Public Enum Direction
    FolderToRar
    RarToFolder
End Enum

Public Enum Act
    None
    Add
    Replace
    Delete
End Enum

Public Class CompareItem
    Public Property Rel As String = ""
    Public Property IsDir As Boolean
    Public Property InFolder As Entry
    Public Property InRar As Entry
    Public Property State As ItemState
    Public Property Checked As Boolean = True

    Public Function ActionFor(dir As Direction, deleteExtra As Boolean) As Act
        Select Case State
            Case ItemState.Same, ItemState.Conflict : Return Act.None
            Case ItemState.OnlyFolder
                If dir = Direction.FolderToRar Then Return Act.Add
                Return If(deleteExtra, Act.Delete, Act.None)
            Case ItemState.OnlyRar
                If dir = Direction.RarToFolder Then Return Act.Add
                Return If(deleteExtra, Act.Delete, Act.None)
            Case Else : Return Act.Replace
        End Select
    End Function

    ''' <summary>True when syncing this way would put an older file over a newer one.</summary>
    Public Function OverwritesNewer(dir As Direction) As Boolean
        Return (dir = Direction.FolderToRar AndAlso State = ItemState.NewerRar) OrElse
               (dir = Direction.RarToFolder AndAlso State = ItemState.NewerFolder)
    End Function
End Class

Public Class CompareResult
    Public Property Folder As String = ""
    Public Property Archive As ArchiveInfo
    ''' <summary>Folder inside the RAR that matches the chosen folder ("" = the root).</summary>
    Public Property Prefix As String = ""
    Public Property Items As New List(Of CompareItem)
    Public Property SkippedLinks As Integer
    Public Property Unreadable As New List(Of String)
    ''' <summary>Same size, other date, and the RAR has no usable checksum for the contents.</summary>
    Public Property Unverified As Integer
End Class

Public Class SyncReport
    Public Property Added As Integer
    Public Property Replaced As Integer
    Public Property Deleted As Integer
    Public Property Problems As New List(Of String)
End Class

Public Class ProgressInfo
    Public Property Text As String = ""
    ''' <summary>0-100 for the whole job, or -1 when unknown.</summary>
    Public Property Percent As Double = -1
    ''' <summary>Seconds left, or -1 when unknown.</summary>
    Public Property SecondsLeft As Double = -1
End Class

Public Module Paths
    Public Const TempMark As String = "~packtwin-"

    Public Function Native(rel As String) As String
        Return If(Path.DirectorySeparatorChar = "\"c, rel, rel.Replace("\"c, Path.DirectorySeparatorChar))
    End Function

    Public Function Under(root As String, rel As String) As String
        Return Path.Combine(root, Native(rel))
    End Function

    ''' <summary>False for names that could end up outside the folder or that Windows can't hold.</summary>
    Public Function IsSafe(rel As String) As Boolean
        If rel = "" OrElse rel.StartsWith("\"c) Then Return False
        For Each part In rel.Split("\"c)
            If part = "" OrElse part = "." OrElse part = ".." Then Return False
            If part.IndexOfAny({":"c, "*"c, "?"c, "<"c, ">"c, "|"c, """"c, "/"c}) >= 0 Then Return False
            If part.Any(Function(c) c < " "c) Then Return False
            If part.EndsWith("."c) OrElse part.EndsWith(" "c) Then Return False
        Next
        Return True
    End Function

    Public Function ParentOf(rel As String) As String
        Dim i = rel.LastIndexOf("\"c)
        Return If(i < 0, "", rel.Substring(0, i))
    End Function
End Module
