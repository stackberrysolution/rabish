/* Arabic names for the modules that only have an English one in TBLForms, so the module
   combo of the approval workflow setup shows them in Arabic. Fills empty names only;
   safe to run more than once. UTF-8: run it from SSMS, or sqlcmd with "-f 65001".
   Run against every database of the installation (SQLConn and SQLConnGeneral). */
SET NOCOUNT ON;

UPDATE f SET FormNameA = n.NameA
FROM   dbo.TBLForms f
JOIN   (VALUES (329, N'Sales',    N'المبيعات'),
               (332, N'Finance',  N'المالية'),
               (333, N'Security', N'الأمان والصلاحيات')) n (FormID, NameE, NameA) ON n.FormID = f.FormID
WHERE  f.ParentID = -1 AND LTRIM(RTRIM(f.FormNameE)) = n.NameE AND NULLIF(LTRIM(RTRIM(f.FormNameA)), N'') IS NULL;

SELECT FormID, FormNameE, FormNameA FROM dbo.TBLForms WHERE FormID IN (329, 332, 333);
GO
