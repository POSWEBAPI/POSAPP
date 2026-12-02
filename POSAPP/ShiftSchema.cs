using System;
using System.Collections.Generic;
using System.Data.SQLite;

namespace POSAPP.Shift
{
    /// <summary>
    /// Adds ShiftId / ShiftUserId to every transaction table so sales, payments, returns and
    /// pending invoices can be separated by shift and by employee.
    /// Safe to call repeatedly (it checks PRAGMA table_info first) and skips tables that
    /// do not exist yet.  Call it again after any code that lazily creates one of these tables.
    /// </summary>
    internal static class ShiftSchema
    {
        private static readonly string[] Tables =
        {
            "SOInvoiceHeader",
            "SOInvoicePayment",
            "SalesReturnHeader",
            "PendingInvoice"
        };

        public static void Ensure(string dbPath)
        {
            using var conn = new SQLiteConnection($"Data Source={dbPath};Version=3;");
            conn.Open();

            foreach (var table in Tables)
            {
                var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var pragma = new SQLiteCommand($"PRAGMA table_info({table});", conn))
                using (var r = pragma.ExecuteReader())
                    while (r.Read()) cols.Add(r["name"].ToString());

                if (cols.Count == 0) continue;   // table not created yet

                if (!cols.Contains("ShiftId"))
                    using (var c = new SQLiteCommand($"ALTER TABLE {table} ADD COLUMN ShiftId INTEGER;", conn))
                        c.ExecuteNonQuery();

                if (!cols.Contains("ShiftUserId"))
                    using (var c = new SQLiteCommand($"ALTER TABLE {table} ADD COLUMN ShiftUserId INTEGER;", conn))
                        c.ExecuteNonQuery();

                using (var c = new SQLiteCommand(
                    $"CREATE INDEX IF NOT EXISTS IX_{table}_Shift ON {table}(ShiftId, ShiftUserId);", conn))
                    c.ExecuteNonQuery();
            }
        }
    }
}