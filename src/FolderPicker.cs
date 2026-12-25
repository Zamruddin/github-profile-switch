using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

// The normal Explorer window for choosing folders. .NET Framework only wraps the old tree-style one.
public static class FolderPicker
{
    const uint PickFolders = 0x20, FileSystemOnly = 0x40, MultiSelect = 0x200;
    const uint FileSystemPath = 0x80058000;

    public static List<string> Pick(IntPtr owner, string title)
    {
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        uint options;
        dialog.GetOptions(out options);
        dialog.SetOptions(options | PickFolders | FileSystemOnly | MultiSelect);
        dialog.SetTitle(title);
        dialog.SetOkButtonLabel("Add folder");
        var paths = new List<string>();
        if (dialog.Show(owner) != 0) return paths; // cancelled
        IShellItemArray items;
        dialog.GetResults(out items);
        uint count;
        items.GetCount(out count);
        for (uint i = 0; i < count; i++)
        {
            IShellItem item;
            items.GetItemAt(i, out item);
            string path;
            item.GetDisplayName(FileSystemPath, out path);
            paths.Add(path);
        }
        return paths;
    }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    class FileOpenDialog { }

    // Method order must match Windows exactly. The unused ones only hold their place.
    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(); void SetFileTypeIndex(); void GetFileTypeIndex(); void Advise(); void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(); void SetFolder(); void GetFolder(); void GetCurrentSelection(); void SetFileName(); void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel(); void GetResult(); void AddPlace(); void SetDefaultExtension(); void Close();
        void SetClientGuid(); void ClearClientData(); void SetFilter();
        void GetResults(out IShellItemArray items);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(); void GetPropertyStore(); void GetPropertyDescriptionList(); void GetAttributes();
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(); void GetParent();
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }
}
