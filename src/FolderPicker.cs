using System;
using System.Windows;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace AnimeRenamer
{
    // Windows Common Item Dialog. Preserve the native IFileDialog vtable order.
    internal static class FolderPicker
    {
        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpenDialog {}
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex();
            void Advise(); void Unadvise();
            void SetOptions(uint flags); void GetOptions(out uint flags);
            void SetDefaultFolder(); void SetFolder(); void GetFolder(); void GetCurrentSelection();
            void SetFileName(); void GetFileName();
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
            void SetOkButtonLabel(); void SetFileNameLabel(); void GetResult(); void AddPlace();
            void SetDefaultExtension(); void Close(); void SetClientGuid(); void ClearClientData(); void SetFilter();
            void GetResults(out IShellItemArray results);
        }
        [ComImport,Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(); void GetPropertyStore(); void GetPropertyDescriptionList(); void GetAttributes();
            void GetCount(out uint count);
            void GetItemAt(uint index,out IShellItem item);
        }
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(); void GetParent();
            void GetDisplayName(uint format,[MarshalAs(UnmanagedType.LPWStr)]out string name);
        }
        public static string[] Pick(Window owner,bool parent=false)
        {
            var dialog=(IFileOpenDialog)new FileOpenDialog();
            IShellItemArray items=null;
            try {
                uint flags;
                dialog.GetOptions(out flags);
                const uint pickFolders=0x20, fileSystem=0x40, multiSelect=0x200, pathMustExist=0x800;
                dialog.SetOptions(flags|pickFolders|fileSystem|(parent?0u:multiSelect)|pathMustExist);
                dialog.SetTitle(parent?"选择包含多部动画的父目录":"选择动画文件夹，可用 Ctrl 或 Shift 多选");
                int hr=dialog.Show(new WindowInteropHelper(owner).Handle);
                if(hr==unchecked((int)0x800704C7)) return new string[0];
                Marshal.ThrowExceptionForHR(hr);
                dialog.GetResults(out items);
                uint count;
                items.GetCount(out count);
                var paths=new string[count];
                for(uint i=0;i<count;i++) {
                    IShellItem item;
                    items.GetItemAt(i,out item);
                    try { item.GetDisplayName(0x80058000,out paths[i]); }
                    finally { Marshal.ReleaseComObject(item); }
                }
                return paths;
            } finally {
                if(items!=null) Marshal.ReleaseComObject(items);
                Marshal.ReleaseComObject(dialog);
            }
        }
    }
}
