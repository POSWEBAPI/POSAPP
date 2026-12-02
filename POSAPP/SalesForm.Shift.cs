using POSAPP.Shift;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.Windows.Forms;
using static POSAPP.login;

namespace POSAPP
{
    // Shift / employee separation for the Sales screen.
    // SalesForm is a partial class, so this file can sit next to SalesForm.cs untouched.
    public partial class SalesForm
    {
        /// <summary>
        /// A sale may only be rung up inside an open shift that belongs to the logged-in user.
        /// </summary>
        private bool EnsureShiftOpenForSale()
        {
            int uid = CurrentUser.UserInfo?.UserID ?? 0;

            if (!ShiftState.IsOpen || ShiftState.ShiftId <= 0)
            {
                ShowAlert("No Shift Open",
                    "You must open a shift before making a sale.\n\nGo to the Shift screen, enter the opening float and open your shift.",
                    AlertKind.Warning);
                return false;
            }

            if (ShiftState.OpenedByUserId != uid)
            {
                ShowAlert("Different User's Shift",
                    "The open shift belongs to another user.\n\nOpen your own shift from the Shift screen to continue.",
                    AlertKind.Warning);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Tags the invoice that SalesRepository.SaveSale just wrote (header + its payments)
        /// with the shift and the employee. Safe to call from a worker thread.
        /// </summary>
        private bool StampShiftOnSale(string invoiceNo, int shiftId, int shiftUserId)
        {
            if (string.IsNullOrWhiteSpace(invoiceNo) || shiftId <= 0) return false;

            try
            {
                // Makes sure ShiftId / ShiftUserId exist even if the tables were created after startup
                ShiftSchema.Ensure(_dbPath);

                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var tx = conn.BeginTransaction();

                int headerRows;
                using (var cmd = new SQLiteCommand(@"
                    UPDATE SOInvoiceHeader
                    SET    ShiftId = @s, ShiftUserId = @u
                    WHERE  InvoiceNo = @inv
                      AND (ShiftId IS NULL OR ShiftId = 0);", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@s", shiftId);
                    cmd.Parameters.AddWithValue("@u", shiftUserId);
                    cmd.Parameters.AddWithValue("@inv", invoiceNo);
                    headerRows = cmd.ExecuteNonQuery();
                }

                using (var cmd = new SQLiteCommand(@"
                    UPDATE SOInvoicePayment
                    SET    ShiftId = @s, ShiftUserId = @u
                    WHERE  (ShiftId IS NULL OR ShiftId = 0)
                      AND  InvoiceID IN (SELECT InvoiceID FROM SOInvoiceHeader WHERE InvoiceNo = @inv);", conn, tx))
                {
                    cmd.Parameters.AddWithValue("@s", shiftId);
                    cmd.Parameters.AddWithValue("@u", shiftUserId);
                    cmd.Parameters.AddWithValue("@inv", invoiceNo);
                    cmd.ExecuteNonQuery();
                }

                tx.Commit();

                if (headerRows == 0)
                    Debug.WriteLine($"StampShiftOnSale: no SOInvoiceHeader row found for InvoiceNo '{invoiceNo}' — " +
                                    "check that SaveSale stores the same invoice number.");
                return headerRows > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("StampShiftOnSale: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Recent-sales list for the CURRENT shift only (replaces the company-wide "today" list).
        /// Returns newest first, same tuple shape SalesRepository.GetTodayRecentSales returns.
        /// </summary>
        private List<(string Invoice, decimal Total, DateTime Date)> GetShiftRecentSales()
        {
            var list = new List<(string, decimal, DateTime)>();
            if (!ShiftState.IsOpen || ShiftState.ShiftId <= 0) return list;

            try
            {
                using var conn = new SQLiteConnection($"Data Source={_dbPath};Version=3;");
                conn.Open();
                using var cmd = new SQLiteCommand(@"
                    SELECT InvoiceNo, TotalInvoiceAmount, COALESCE(CreatedDate, PostingDate)
                    FROM   SOInvoiceHeader
                    WHERE  SalesStatus != 0 AND ShiftId = @s
                    ORDER  BY CreatedDate DESC
                    LIMIT  50;", conn);
                cmd.Parameters.AddWithValue("@s", ShiftState.ShiftId);

                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string inv = r.IsDBNull(0) ? "" : Convert.ToString(r.GetValue(0)) ?? "";
                    decimal tot = r.IsDBNull(1) ? 0m : Convert.ToDecimal(r.GetValue(1));
                    DateTime dt = DateTime.TryParse(r.IsDBNull(2) ? "" : Convert.ToString(r.GetValue(2)), out var d)
                                  ? d : DateTime.Now;
                    list.Add((inv, tot, dt));
                }
            }
            catch (Exception ex) { Debug.WriteLine("GetShiftRecentSales: " + ex.Message); }

            return list;
        }
    }
}