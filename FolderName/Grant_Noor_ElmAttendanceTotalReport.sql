/*
  Employees/Index: gives user "Noor" ONLY the link
  "Total Monthly Attendance Report (Elm)" / إجمالي الحضور الشهري (علم).
  Creates the control and registers it on the form if that was not done yet, so
  Control_EmployeesElmAttendanceTotalReport.sql is NOT needed first
  (that script grants every user who holds control 1012).
  The company / system type / parent are copied from Noor's own row for control 1012.
  Idempotent.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
DECLARE @UserName nvarchar(100) = N'Noor',
        @ControlName nvarchar(200) = N'Total Monthly Attendance Report (Elm)',
        @SourceControlID int = 1012, @FormID int = 6,
        @UserID int, @ControlID int;

IF (SELECT COUNT(*) FROM dbo.TBLUsers WHERE UserName = @UserName) <> 1
    THROW 50001, N'Expected exactly one user named Noor.', 1;
SELECT @UserID = UserID FROM dbo.TBLUsers WHERE UserName = @UserName;

IF NOT EXISTS (SELECT 1 FROM dbo.TBLAuthority
               WHERE UserID = @UserID AND FormID = @FormID AND ControlID = @SourceControlID)
    THROW 50002, N'Noor does not hold control 1012 on the Employees form, nothing to copy from.', 1;

BEGIN TRAN;

SELECT TOP (1) @ControlID = ControlID FROM dbo.TBLControls WITH (UPDLOCK, HOLDLOCK)
WHERE ControlName = @ControlName ORDER BY ControlID;

IF @ControlID IS NULL
BEGIN
    SELECT @ControlID = ISNULL(MAX(ControlID), 0) + 1 FROM dbo.TBLControls WITH (UPDLOCK, HOLDLOCK);
    INSERT INTO dbo.TBLControls (ControlID, ControlName, CreatedUser, createdDate, ModifiedUser, ModifiedDate)
    VALUES (@ControlID, @ControlName, 0, GETDATE(), 0, GETDATE());
END

INSERT INTO dbo.TBLFormControlRelation (FormID, ControlID, SystemTypeID, InEndUserModule)
SELECT DISTINCT r.FormID, @ControlID, r.SystemTypeID, r.InEndUserModule
FROM dbo.TBLFormControlRelation r
WHERE r.ControlID = @SourceControlID AND r.FormID = @FormID
  AND NOT EXISTS (SELECT 1 FROM dbo.TBLFormControlRelation c
                  WHERE c.FormID = r.FormID AND c.ControlID = @ControlID AND c.SystemTypeID = r.SystemTypeID);

INSERT INTO dbo.TBLAuthority (UserID, FormID, ControlID, CompanyID, SystemTypeID, CreatedUser, CreatedDate, ParentID)
SELECT DISTINCT a.UserID, a.FormID, @ControlID, a.CompanyID, a.SystemTypeID, 0, GETDATE(), a.ParentID
FROM dbo.TBLAuthority a
WHERE a.UserID = @UserID AND a.FormID = @FormID AND a.ControlID = @SourceControlID
  AND NOT EXISTS (SELECT 1 FROM dbo.TBLAuthority z
                  WHERE z.UserID = a.UserID AND z.FormID = a.FormID AND z.ControlID = @ControlID
                    AND z.CompanyID = a.CompanyID AND z.SystemTypeID = a.SystemTypeID);

COMMIT;

SELECT u.UserName, a.ControlID, a.CompanyID, a.SystemTypeID
FROM dbo.TBLAuthority a JOIN dbo.TBLUsers u ON u.UserID = a.UserID
WHERE a.ControlID = @ControlID;
