using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SessionTree
{
    // IFileOperation is used on the STA thread. No permanent-delete fallback.
    static class RecycleBin
    {
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);

        [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr changes);
            void SetOwnerWindow(IntPtr window);
            void ApplyPropertiesToItem(IntPtr item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
            void RenameItems(IntPtr items, IntPtr name);
            void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void MoveItems(IntPtr items, IntPtr folder);
            void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void CopyItems(IntPtr items, IntPtr folder);
            void DeleteItem(IntPtr item, [MarshalAs(UnmanagedType.Interface)] IRecycleSink sink);
            void DeleteItems(IntPtr items);
            void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
            void PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        public static void Move(string path, IntPtr owner)
        {
            var cls = new Guid("3AD05575-8857-4850-9277-11B85BDB8E09");
            var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(cls, true));
            IntPtr item = IntPtr.Zero;
            var sink = new RecycleSink();
            try
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
                const uint RecycleOnDelete = 0x80000, WantNukeWarning = 0x4000, AddUndoRecord = 0x20000000;
                op.SetOwnerWindow(owner);
                op.SetOperationFlags(RecycleOnDelete | WantNukeWarning | AddUndoRecord);
                op.DeleteItem(item, sink);
                op.PerformOperations();
                bool aborted;
                op.GetAnyOperationsAborted(out aborted);
                if (aborted || !sink.Recycled || Directory.Exists(path))
                    throw new IOException("未能确认目录已移到回收站，请检查原路径。\n" + path);
            }
            finally
            {
                if (item != IntPtr.Zero) Marshal.Release(item);
                Marshal.FinalReleaseComObject(op);
            }
        }
    }

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRecycleSink
    {
        void StartOperations();
        void FinishOperations(int result);
        void PreRenameItem(uint flags, IntPtr item, IntPtr name);
        void PostRenameItem(uint flags, IntPtr item, IntPtr name, int hr, IntPtr created);
        void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created);
        void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
        void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        void PostDeleteItem(uint flags, IntPtr item, int hr, IntPtr created);
        void PreNewItem(uint flags, IntPtr folder, IntPtr name);
        void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attrs, int hr, IntPtr created);
        void UpdateProgress(uint total, uint done);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class RecycleSink : IRecycleSink
    {
        public bool Recycled { get; private set; }

        public int PreDeleteItem(uint flags, IntPtr item)
        {
            const uint RecycleIfPossible = 0x80;
            return (flags & RecycleIfPossible) == 0 ? unchecked((int)0x80004004) : 0;
        }
        public void PostDeleteItem(uint flags, IntPtr item, int hr, IntPtr created)
        {
            Recycled = hr >= 0 && created != IntPtr.Zero;
        }
        public void StartOperations() { }
        public void FinishOperations(int result) { }
        public void PreRenameItem(uint flags, IntPtr item, IntPtr name) { }
        public void PostRenameItem(uint flags, IntPtr item, IntPtr name, int hr, IntPtr created) { }
        public void PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created) { }
        public void PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { }
        public void PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int hr, IntPtr created) { }
        public void PreNewItem(uint flags, IntPtr folder, IntPtr name) { }
        public void PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attrs, int hr, IntPtr created) { }
        public void UpdateProgress(uint total, uint done) { }
        public void ResetTimer() { }
        public void PauseTimer() { }
        public void ResumeTimer() { }
    }
}
