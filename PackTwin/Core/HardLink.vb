Imports System.IO
Imports System.Runtime.InteropServices

''' <summary>
''' A second name for the same file: made at once and without using space. 7-Zip, Rar.exe and the .omni engine never write into an archive, they
''' make a new file and put it under the name they were given. So they can work on the second name and the real archive stays as it is.
''' </summary>
Public Module HardLink
    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Function CreateHardLinkW(newName As String, existing As String, reserved As IntPtr) As <MarshalAs(UnmanagedType.Bool)> Boolean
    End Function
    <DllImport("libc", SetLastError:=True)>
    Private Function link(<MarshalAs(UnmanagedType.LPUTF8Str)> existing As String, <MarshalAs(UnmanagedType.LPUTF8Str)> newName As String) As Integer
    End Function

    ''' <summary>False when the drive can't (FAT, exFAT, many network drives); then a real copy is needed.</summary>
    Public Function Create(newName As String, existing As String) As Boolean
        Try
            ' Attributes belong to the file, not to the name: a read-only file could not be cleaned up without changing the original.
            If (File.GetAttributes(existing) And FileAttributes.ReadOnly) <> 0 Then Return False
            If OperatingSystem.IsWindows() Then Return CreateHardLinkW(newName, existing, IntPtr.Zero)
            Return link(existing, newName) = 0
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is DllNotFoundException
            Return False
        End Try
    End Function

    ''' <summary>A good guess for the time estimate, without trying.</summary>
    Public Function Likely(file As String) As Boolean
        Try
            Return (IO.File.GetAttributes(file) And FileAttributes.ReadOnly) = 0 AndAlso {"NTFS", "ReFS"}.Contains(New DriveInfo(Path.GetPathRoot(file)).DriveFormat)
        Catch ex As Exception
            Return False
        End Try
    End Function
End Module
