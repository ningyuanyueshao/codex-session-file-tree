using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SessionTree
{
    // Read-only adapter for the SQLite library in Windows 10/11. Strings are
    // explicitly marshalled as UTF-8/UTF-16, including non-ASCII profile names.
    sealed class Database : IDisposable
    {
        const string Lib = "winsqlite3.dll";
        const CallingConvention C = CallingConvention.Cdecl;
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_busy_timeout(IntPtr db, int timeout);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib, CallingConvention=C)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        [DllImport(Lib, CallingConvention=C, CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int length, out IntPtr stmt, IntPtr tail);
        [DllImport(Lib, CallingConvention=C, CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int sqlite3_bind_text16(IntPtr stmt, int index, string value, int length, IntPtr lifetime);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(Lib, CallingConvention=C)] static extern IntPtr sqlite3_column_text16(IntPtr stmt, int i);
        [DllImport(Lib, CallingConvention=C)] static extern int sqlite3_column_bytes16(IntPtr stmt, int i);

        IntPtr db;

        public Database(string path)
        {
            try
            {
                Check(sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, 1 /* SQLITE_OPEN_READONLY */, IntPtr.Zero));
                Check(sqlite3_busy_timeout(db, 350));
                foreach (var row in Read("PRAGMA query_only=ON")) { }
                foreach (var row in Read("BEGIN")) { }
            }
            catch { Dispose(); throw; }
        }

        void Check(int rc)
        {
            if (rc != 0) throw new IOException(db == IntPtr.Zero ? "无法读取索引" : Marshal.PtrToStringUni(sqlite3_errmsg16(db)));
        }
        public IEnumerable<string[]> Read(string sql, params string[] args)
        {
            IntPtr stmt = IntPtr.Zero;
            try
            {
                Check(sqlite3_prepare16_v2(db, sql, -1, out stmt, IntPtr.Zero));
                for (int i = 0; i < args.Length; i++)
                    Check(sqlite3_bind_text16(stmt, i + 1, args[i], -1, new IntPtr(-1)));
                int n = sqlite3_column_count(stmt);
                for (;;)
                {
                    int rc = sqlite3_step(stmt);
                    if (rc == 101) yield break; // SQLITE_DONE
                    if (rc != 100) Check(rc);   // SQLITE_ROW
                    var row = new string[n];
                    for (int i = 0; i < n; i++)
                    {
                        var p = sqlite3_column_text16(stmt, i);
                        row[i] = p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p, sqlite3_column_bytes16(stmt, i) / 2);
                    }
                    yield return row;
                }
            }
            finally { if (stmt != IntPtr.Zero) sqlite3_finalize(stmt); }
        }
        public void Dispose()
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
            db = IntPtr.Zero;
        }
    }
}
