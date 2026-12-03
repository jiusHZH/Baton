using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace CollaborationChatPreview
{
    internal static class NativeFolderPicker
    {
        private sealed class WindowOwnerWrapper : Forms.IWin32Window
        {
            private readonly IntPtr handle;
            public WindowOwnerWrapper(IntPtr handle) { this.handle = handle; }
            public IntPtr Handle { get { return handle; } }
        }

        public static string PickFolder(Window owner, string title, string initialDirectory)
        {
            string resolvedInitial = NormalizeInitialDirectory(initialDirectory);
            try
            {
                return PickFolderVista(owner, title, resolvedInitial);
            }
            catch (Exception error)
            {
                if (error is OutOfMemoryException || error is StackOverflowException) throw;
            }

            using (var picker = new Forms.FolderBrowserDialog { Description = title ?? "选择文件夹", ShowNewFolderButton = false })
            {
                if (resolvedInitial != null) picker.SelectedPath = resolvedInitial;
                IntPtr ownerHwnd = GetOwnerHandle(owner);
                Forms.DialogResult result = ownerHwnd != IntPtr.Zero
                    ? picker.ShowDialog(new WindowOwnerWrapper(ownerHwnd))
                    : picker.ShowDialog();
                return result == Forms.DialogResult.OK ? picker.SelectedPath : null;
            }
        }

        private static string NormalizeInitialDirectory(string initialDirectory)
        {
            if (string.IsNullOrWhiteSpace(initialDirectory)) return null;
            try
            {
                string full = Path.GetFullPath(initialDirectory.Trim());
                return Directory.Exists(full) ? full : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static IntPtr GetOwnerHandle(Window owner)
        {
            if (owner == null) return IntPtr.Zero;
            try
            {
                var helper = new WindowInteropHelper(owner);
                return helper.Handle != IntPtr.Zero ? helper.Handle : helper.EnsureHandle();
            }
            catch (InvalidOperationException)
            {
                return IntPtr.Zero;
            }
        }

        private static string PickFolderVista(Window owner, string title, string initialDirectory)
        {
            var dialog = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_NOCHANGEDIR);
                if (!string.IsNullOrWhiteSpace(title)) dialog.SetTitle(title);
                if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                {
                    IShellItem folder = null;
                    Guid iid = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(initialDirectory, IntPtr.Zero, ref iid, out folder) == 0 && folder != null)
                    {
                        try { dialog.SetFolder(folder); }
                        finally { Marshal.ReleaseComObject(folder); }
                    }
                }
                IntPtr hwnd = GetOwnerHandle(owner);
                int hr = dialog.Show(hwnd);
                if (hr == unchecked((int)0x800704C7)) return null; // ERROR_CANCELLED
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);
                IShellItem result;
                dialog.GetResult(out result);
                if (result == null) return null;
                try
                {
                    string path;
                    result.GetDisplayName(SIGDN_FILESYSPATH, out path);
                    return path;
                }
                finally { Marshal.ReleaseComObject(result); }
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }

        private const uint FOS_NOCHANGEDIR = 0x00000008;
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW { }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }
}
