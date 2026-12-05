-- Requires the appointment/referral schema through the 4 December update.
-- Keep the role/notice check and referral state change in the appointment transaction.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF ISNULL(COLUMNPROPERTY(OBJECT_ID(N'dbo.Referral'), N'ExpiresAt', 'IsComputed'), 1) <> 0
    THROW 51000, 'Apply the stored Referral.ExpiresAt migration before changing appointment cancellation.', 1;
GO

CREATE OR ALTER TRIGGER dbo.TR_Appointment_CheckCancellation
ON dbo.Appointment
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.AppointmentId = i.AppointmentId
        WHERE i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
    )
        RETURN;

    DECLARE @ActorId int = TRY_CONVERT(int, SESSION_CONTEXT(N'UserId'));
    DECLARE @Role nvarchar(50) = (SELECT RoleName FROM Security.CurrentUserRole);

    IF @Role IN ('AdministrativeStaff', 'SystemAdministrator')
        RETURN;

    IF @ActorId IS NULL OR @Role IS NULL OR @Role NOT IN ('Patient', 'Specialist')
        THROW 50006, 'Authorization error: this user cannot cancel appointments.', 1;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN deleted d ON d.AppointmentId = i.AppointmentId
        LEFT JOIN dbo.Patient p ON p.PatientId = i.PatientId
        LEFT JOIN dbo.Specialist s ON s.SpecialistId = i.SpecialistId
        WHERE i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
          AND (
            (@Role = 'Patient' AND (p.UserId IS NULL OR p.UserId <> @ActorId))
            OR (@Role = 'Specialist' AND (s.UserId IS NULL OR s.UserId <> @ActorId))
          )
    )
        THROW 50006, 'Authorization error: patients and specialists can only cancel their own appointments.', 1;

    DECLARE @NoticeHours int = (
        SELECT TRY_CONVERT(int, SettingValue) FROM dbo.Setting WHERE SettingKey = 'ChangeCancelNoticeHours'
    );
    IF @NoticeHours IS NULL OR @NoticeHours <= 0 SET @NoticeHours = 48;

    IF EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.AppointmentId = i.AppointmentId
        WHERE i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
          AND i.StartTime <= DATEADD(HOUR, @NoticeHours, dbo.GetLocalTime())
    )
        THROW 50005, 'Cancellation restriction: the appointment is within the notice window.', 1;
END;
GO

CREATE OR ALTER TRIGGER dbo.TR_Appointment_OnCancel
ON dbo.Appointment
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT EXISTS (
        SELECT 1 FROM inserted i JOIN deleted d ON d.AppointmentId = i.AppointmentId
        WHERE i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
    )
        RETURN;

    DECLARE @Now datetime2 = dbo.GetLocalTime();
    DECLARE @ValidityDays int = (
        SELECT TRY_CONVERT(int, SettingValue) FROM dbo.Setting WHERE SettingKey = 'ReferralValidityDays'
    );
    IF @ValidityDays IS NULL OR @ValidityDays <= 0 SET @ValidityDays = 14;

    DECLARE @NewExpiry datetime2 = DATEADD(DAY, @ValidityDays, @Now);
    DECLARE @UpdatedTreatments table (ReferralId int NOT NULL, Status nvarchar(20) NOT NULL);

    -- Only return the cancelled booking's treatment when no active appointment still uses it.
    UPDATE rt
    SET Status = CASE WHEN DATEADD(MONTH, 2, r.CreatedAt) > @Now THEN 'Open' ELSE 'Closed' END
    OUTPUT inserted.ReferralId, inserted.Status INTO @UpdatedTreatments (ReferralId, Status)
    FROM dbo.ReferralTreatment rt
    JOIN dbo.Referral r ON r.ReferralId = rt.ReferralId
    WHERE rt.Status = 'Scheduled'
      AND EXISTS (
          SELECT 1 FROM inserted i JOIN deleted d ON d.AppointmentId = i.AppointmentId
          WHERE i.ReferralTreatmentId = rt.ReferralTreatmentId
            AND i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
      )
      AND NOT EXISTS (
          SELECT 1 FROM dbo.Appointment a
          WHERE a.ReferralTreatmentId = rt.ReferralTreatmentId
            AND a.Status = 'Not completed' AND a.CancelledAt IS NULL
      );

    UPDATE r
    SET ExpiresAt = CASE
        WHEN @NewExpiry >= limits.AbsoluteExpiry OR r.ExpiresAt >= limits.AbsoluteExpiry THEN limits.AbsoluteExpiry
        WHEN r.ExpiresAt >= @NewExpiry THEN r.ExpiresAt
        ELSE @NewExpiry
    END
    FROM dbo.Referral r
    CROSS APPLY (VALUES (DATEADD(MONTH, 2, r.CreatedAt))) limits(AbsoluteExpiry)
    WHERE EXISTS (
        SELECT 1 FROM @UpdatedTreatments t WHERE t.ReferralId = r.ReferralId AND t.Status = 'Open'
    );

    IF (SELECT RoleName FROM Security.CurrentUserRole) = 'AdministrativeStaff' AND TRIGGER_NESTLEVEL() = 1
    BEGIN
        DECLARE @PreviousAccessContext sql_variant = SESSION_CONTEXT(N'IsGrantingAppointmentAccess');
        EXEC sys.sp_set_session_context @key = N'IsGrantingAppointmentAccess', @value = 1;

        BEGIN TRY
            UPDATE ra
            SET RevokedAt = @Now
            FROM dbo.RecordAccess ra
            JOIN dbo.Specialist s ON s.UserId = ra.UserId
            JOIN inserted i ON i.PatientId = ra.PatientId AND i.SpecialistId = s.SpecialistId
            JOIN deleted d ON d.AppointmentId = i.AppointmentId
            WHERE i.Status = 'Cancelled' AND d.Status <> 'Cancelled'
              AND ra.RevokedAt IS NULL
              AND NOT EXISTS (
                  SELECT 1 FROM dbo.Appointment a
                  WHERE a.PatientId = i.PatientId AND a.SpecialistId = i.SpecialistId
                    AND (a.Status = 'Completed' OR (a.Status = 'Not completed' AND a.CancelledAt IS NULL))
              );
        END TRY
        BEGIN CATCH
            EXEC sys.sp_set_session_context @key = N'IsGrantingAppointmentAccess', @value = @PreviousAccessContext;
            THROW;
        END CATCH

        EXEC sys.sp_set_session_context @key = N'IsGrantingAppointmentAccess', @value = @PreviousAccessContext;
    END
END;
GO

COMMIT TRANSACTION;
GO
