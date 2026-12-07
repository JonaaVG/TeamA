-- Portable fixture database used by the shared tests.
-- The runner applies the repository's appointment and patient access migrations after this script.
-- Run with sqlcmd -b -d master -v TestDatabase=TestGentleHealers -i scripts/testing/schema.sql.
:ON ERROR EXIT

DECLARE @DatabaseName nvarchar(4000) = N'$(TestDatabase)';
DECLARE @StoryPrefix nvarchar(30) = N'TestGentleHealersStory';
DECLARE @StorySuffix nvarchar(4000) = SUBSTRING(@DatabaseName, LEN(@StoryPrefix) + 1, 4000);

IF DB_NAME() <> N'master'
    THROW 51000, 'Connect to master on the disposable SQL Server.', 1;

IF NOT (
       @DatabaseName COLLATE Latin1_General_100_BIN2 = N'TestGentleHealers'
       AND DATALENGTH(@DatabaseName) = DATALENGTH(N'TestGentleHealers')
   ) AND NOT (
       LEFT(@DatabaseName, LEN(@StoryPrefix)) COLLATE Latin1_General_100_BIN2 = @StoryPrefix
       AND DATALENGTH(@StorySuffix) BETWEEN 2 AND 64
       AND @StorySuffix COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9A-Fa-f]%'
   )
    THROW 51000, 'Unsupported scratch database name.', 1;

IF DB_ID(N'GentleHealers') IS NOT NULL
    THROW 51000, 'Refusing to run on a SQL Server hosting the regular project database.', 1;

IF DB_ID(@DatabaseName) IS NOT NULL
    THROW 51000, 'The scratch database already exists.', 1;

DECLARE @CreateDatabase nvarchar(max) = N'CREATE DATABASE ' + QUOTENAME(@DatabaseName);
EXEC sys.sp_executesql @CreateDatabase;
GO

USE [$(TestDatabase)];
GO

-- Create helper function for local time (W. Europe Standard Time / Amsterdam)
IF OBJECT_ID(N'dbo.GetLocalTime', N'FN') IS NULL
BEGIN
    EXEC('
    CREATE FUNCTION dbo.GetLocalTime()
    RETURNS DATETIME2
    AS
    BEGIN
        RETURN CAST(SYSDATETIMEOFFSET() AT TIME ZONE ''W. Europe Standard Time'' AS DATETIME2);
    END;');
END
GO

-- ============================================================================
-- 1. USERS, ROLES & AUTHENTICATION
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Role' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Role (
        RoleId  INT IDENTITY(1,1) CONSTRAINT PK_Role PRIMARY KEY,
        Name    NVARCHAR(50) NOT NULL CONSTRAINT UQ_Role_Name UNIQUE
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'AppUser' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE AppUser (
        UserId        INT IDENTITY(1,1) CONSTRAINT PK_AppUser PRIMARY KEY,
        RoleId        INT NOT NULL CONSTRAINT FK_UserRole_Role REFERENCES Role(RoleId),
        Email         NVARCHAR(256) NOT NULL CONSTRAINT UQ_AppUser_Email UNIQUE,
        PasswordHash  NVARCHAR(255) NULL,
        FirstName     NVARCHAR(100) NOT NULL,
        LastName      NVARCHAR(100) NOT NULL,
        Status        NVARCHAR(20) NOT NULL CONSTRAINT DF_AppUser_Status DEFAULT 'Invited'
                      CONSTRAINT CK_AppUser_Status CHECK (Status IN ('Invited','Active','Blocked','Inactive')),
        CreatedAt     DATETIME2 NOT NULL CONSTRAINT DF_AppUser_CreatedAt DEFAULT dbo.GetLocalTime(),
        LastLoginAt   DATETIME2 NULL
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'UserToken' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE UserToken (
        UserTokenId  INT IDENTITY(1,1) CONSTRAINT PK_UserToken PRIMARY KEY,
        UserId       INT NOT NULL CONSTRAINT FK_UserToken_AppUser REFERENCES AppUser(UserId),
        Type         NVARCHAR(20) NOT NULL
                     CONSTRAINT CK_UserToken_Type CHECK (Type IN ('Activation','PasswordReset')),
        TokenHash    NVARCHAR(255) NOT NULL,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_UserToken_CreatedAt DEFAULT dbo.GetLocalTime(),
        ExpiresAt AS DATEADD(HOUR, 24, CreatedAt) PERSISTED,
        UsedAt       DATETIME2 NULL
    );
END
GO

-- ============================================================================
-- 2. REFERENCE DATA & FLEXIBLE LOCATION OPENING HOURS
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'HealthInsurer' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE HealthInsurer (
        HealthInsurerId    INT IDENTITY(1,1) CONSTRAINT PK_HealthInsurer PRIMARY KEY,
        [Name]             NVARCHAR(150) NOT NULL CONSTRAINT UQ_HealthInsurer_Name UNIQUE
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'HealthInsurerUser' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE HealthInsurerUser (
        UserId             INT NOT NULL CONSTRAINT PK_HealthInsurerUser PRIMARY KEY
                           CONSTRAINT FK_HealthInsurerUser_AppUser REFERENCES AppUser(UserId),
        HealthInsurerId    INT NOT NULL CONSTRAINT FK_HealthInsurerUser_Insurer REFERENCES HealthInsurer(HealthInsurerId)
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Location' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE [Location] (
        LocationId          INT IDENTITY(1,1) CONSTRAINT PK_Location PRIMARY KEY,
        Name                NVARCHAR(100) NOT NULL,
        Street              NVARCHAR(150) NOT NULL,
        HouseNumber         INT NOT NULL,
        HouseNumberAddition NVARCHAR(10) NULL,
        PostalCode          CHAR(6) NOT NULL,
        City                NVARCHAR(100) NOT NULL
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Specialty' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Specialty (
        SpecialtyId  INT IDENTITY(1,1) CONSTRAINT PK_Specialty PRIMARY KEY,
        [Name]       NVARCHAR(100) NOT NULL CONSTRAINT UQ_Specialty_Name UNIQUE,
        LocationId   INT NOT NULL CONSTRAINT FK_Specialty_Location REFERENCES [Location](LocationId)
    );
END
GO

-- Flexible Opening Hours per day of the week per location (1 = Monday .. 7 = Sunday)
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'LocationOpeningHours' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE LocationOpeningHours (
        LocationOpeningHoursId INT IDENTITY(1,1) CONSTRAINT PK_LocationOpeningHours PRIMARY KEY,
        LocationId             INT NOT NULL CONSTRAINT FK_LocHours_Location REFERENCES [Location](LocationId),
        DayOfWeek              INT NOT NULL CONSTRAINT CK_LocHours_Day CHECK (DayOfWeek BETWEEN 1 AND 7),
        OpeningTime            TIME(0) NULL,
        ClosingTime            TIME(0) NULL,
        IsClosed               BIT NOT NULL CONSTRAINT DF_LocHours_IsClosed DEFAULT 0,
        CONSTRAINT CK_LocHours_Times CHECK (OpeningTime < ClosingTime)
    );
    CREATE UNIQUE INDEX UX_LocationOpeningHours_Day ON LocationOpeningHours(LocationId, DayOfWeek);
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Setting' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Setting (
        SettingKey    NVARCHAR(100) NOT NULL CONSTRAINT PK_Setting PRIMARY KEY,
        SettingValue  NVARCHAR(255) NOT NULL,
        Description   NVARCHAR(255) NULL
    );
END
GO

-- ============================================================================
-- 3. GP PRACTICES, GENERAL PRACTITIONERS, PATIENTS & SPECIALISTS
-- ============================================================================

-- Multiple GP Practices possible, with granular address fields
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'GeneralPractitionerPractice' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE GeneralPractitionerPractice (
        PracticeId          INT IDENTITY(1,1) CONSTRAINT PK_GeneralPractitionerPractice PRIMARY KEY,
        PracticeName        NVARCHAR(150) NOT NULL CONSTRAINT UQ_GPPractice_Name UNIQUE,
        Email               NVARCHAR(256) NOT NULL CONSTRAINT UQ_GPPractice_Email UNIQUE,
        Street              NVARCHAR(150) NOT NULL,
        HouseNumber         INT NOT NULL,
        HouseNumberAddition NVARCHAR(10) NULL,
        PostalCode          CHAR(6) NOT NULL,
        City                NVARCHAR(100) NOT NULL,
        Phone               NVARCHAR(30) NULL,
        CreatedAt           DATETIME2 NOT NULL CONSTRAINT DF_GPPractice_CreatedAt DEFAULT dbo.GetLocalTime()
    );
END
GO

-- Individual General Practitioners belonging to a Practice
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'GeneralPractitioner' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE GeneralPractitioner (
        GeneralPractitionerId INT IDENTITY(1,1) CONSTRAINT PK_GeneralPractitioner PRIMARY KEY,
        UserId                INT NOT NULL CONSTRAINT UQ_GeneralPractitioner_AppUser UNIQUE
                              CONSTRAINT FK_GeneralPractitioner_AppUser REFERENCES AppUser(UserId),
        PracticeId            INT NOT NULL CONSTRAINT FK_GeneralPractitioner_Practice REFERENCES GeneralPractitionerPractice(PracticeId)
    );
END
GO

-- Patients (linked directly to at most 1 GP Practice via PracticeId)
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Patient' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Patient (
        PatientId           INT IDENTITY(1,1) CONSTRAINT PK_Patient PRIMARY KEY,
        UserId              INT NOT NULL CONSTRAINT UQ_Patient_AppUser UNIQUE
                            CONSTRAINT FK_Patient_AppUser REFERENCES AppUser(UserId),
        PracticeId          INT NOT NULL CONSTRAINT FK_Patient_Practice REFERENCES GeneralPractitionerPractice(PracticeId),
        Bsn                 CHAR(9) NOT NULL CONSTRAINT UQ_Patient_Bsn UNIQUE,
        DateOfBirth         DATE NOT NULL,
        Street              NVARCHAR(150) NULL,
        HouseNumber         INT NULL,
        HouseNumberAddition NVARCHAR(10) NULL,
        PostalCode          CHAR(6) NULL,
        City                NVARCHAR(100) NULL,
        Phone               NVARCHAR(20) NULL,
        HealthInsurerId     INT NULL CONSTRAINT FK_Patient_HealthInsurer REFERENCES HealthInsurer(HealthInsurerId),
        PolicyNumber        NVARCHAR(50) NULL
    );
END
GO

-- Specialists (can hold one or multiple specialties via SpecialistSpecialty)
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Specialist' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Specialist (
        SpecialistId  INT IDENTITY(1,1) CONSTRAINT PK_Specialist PRIMARY KEY,
        UserId        INT NOT NULL CONSTRAINT UQ_Specialist_AppUser UNIQUE
                      CONSTRAINT FK_Specialist_AppUser REFERENCES AppUser(UserId)
    );
END
GO

-- Junction table allowing a Specialist to have 1 or more Specialties
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'SpecialistSpecialty' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE SpecialistSpecialty (
        SpecialistId  INT NOT NULL CONSTRAINT FK_SpecSpec_Specialist REFERENCES Specialist(SpecialistId),
        SpecialtyId   INT NOT NULL CONSTRAINT FK_SpecSpec_Specialty REFERENCES Specialty(SpecialtyId),
        CONSTRAINT PK_SpecialistSpecialty PRIMARY KEY (SpecialistId, SpecialtyId)
    );
END
GO

-- Specialist Unavailability
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'SpecialistUnavailability' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE SpecialistUnavailability (
        SpecialistUnavailabilityId INT IDENTITY(1,1) CONSTRAINT PK_SpecialistUnavailability PRIMARY KEY,
        SpecialistId               INT NOT NULL CONSTRAINT FK_Unavailability_Specialist REFERENCES Specialist(SpecialistId),
        FromTime                   DATETIME2 NOT NULL,
        ToTime                     DATETIME2 NOT NULL,
        Reason                     NVARCHAR(200) NULL,
        CONSTRAINT CK_Unavailability_Period CHECK (ToTime > FromTime)
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'SpecialistCalendarConnection' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE dbo.SpecialistCalendarConnection (
        SpecialistUserId      INT           NOT NULL,
        RefreshTokenProtected NVARCHAR(MAX) NOT NULL,
        Status                NVARCHAR(20)  NOT NULL
            CONSTRAINT DF_SpecialistCalendarConnection_Status DEFAULT 'Connected',
        ConnectedAt           DATETIME2     NOT NULL
            CONSTRAINT DF_SpecialistCalendarConnection_ConnectedAt DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_SpecialistCalendarConnection PRIMARY KEY (SpecialistUserId),
        CONSTRAINT FK_SpecialistCalendarConnection_Specialist
            FOREIGN KEY (SpecialistUserId) REFERENCES dbo.Specialist (UserId),
        CONSTRAINT CK_SpecialistCalendarConnection_Status
            CHECK (Status IN ('Connected', 'Expired'))
    );
END
GO

-- ============================================================================
-- 4. TREATMENT CATALOGUE & IMPORTS
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ImportBatch' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE ImportBatch (
        ImportBatchId     INT IDENTITY(1,1) CONSTRAINT PK_ImportBatch PRIMARY KEY,
        Type              NVARCHAR(20) NOT NULL
                          CONSTRAINT CK_ImportBatch_Type CHECK (Type IN ('TreatmentCodes','Patients','Practices')),
        FileName          NVARCHAR(255) NOT NULL,
        ImportedByUserId  INT NOT NULL CONSTRAINT FK_ImportBatch_AppUser REFERENCES AppUser(UserId),
        ImportedAt        DATETIME2 NOT NULL CONSTRAINT DF_ImportBatch_ImportedAt DEFAULT dbo.GetLocalTime(),
        [RowCount]        INT NULL,
        Status            NVARCHAR(20) NOT NULL
                          CONSTRAINT CK_ImportBatch_Status CHECK (Status IN ('Succeeded','Rejected')),
        ErrorMessage      NVARCHAR(MAX) NULL
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'TreatmentCode' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE TreatmentCode (
        TreatmentCodeId    INT IDENTITY(1,1) CONSTRAINT PK_TreatmentCode PRIMARY KEY,
        CareCode           NVARCHAR(30) NOT NULL,
        Description        NVARCHAR(255) NOT NULL,
        PreparationNote    NVARCHAR(500) NULL,
        SpecialtyId        INT NOT NULL CONSTRAINT FK_TreatmentCode_Specialty REFERENCES Specialty(SpecialtyId),
        DurationQuarters   INT NOT NULL CONSTRAINT CK_TreatmentCode_Duration CHECK (DurationQuarters > 0),
        Cost               DECIMAL(10,2) NOT NULL CONSTRAINT CK_TreatmentCode_Cost CHECK (Cost >= 0),
        IsActive           BIT NOT NULL CONSTRAINT DF_TreatmentCode_IsActive DEFAULT 1,
        DeactivatedAt      DATETIME2 NULL,
        ImportBatchId      INT NULL CONSTRAINT FK_TreatmentCode_ImportBatch REFERENCES ImportBatch(ImportBatchId)
    );
    CREATE UNIQUE INDEX UX_TreatmentCode_ActiveCareCode ON TreatmentCode(CareCode) WHERE IsActive = 1;
END
GO

-- ============================================================================
-- 5. REFERRALS
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Referral' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Referral (
        ReferralId            INT IDENTITY(1,1) CONSTRAINT PK_Referral PRIMARY KEY,
        PatientId             INT NOT NULL CONSTRAINT FK_Referral_Patient REFERENCES Patient(PatientId),
        GeneralPractitionerId INT NOT NULL CONSTRAINT FK_Referral_GP REFERENCES GeneralPractitioner(GeneralPractitionerId),
        CreatedAt             DATETIME2 NOT NULL CONSTRAINT DF_Referral_CreatedAt DEFAULT dbo.GetLocalTime(),
        ExpiresAt             DATETIME2 NOT NULL
                              CONSTRAINT DF_Referral_ExpiresAt DEFAULT (DATEADD(WEEK, 2, dbo.GetLocalTime()))
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ReferralTreatment' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE ReferralTreatment (
        ReferralTreatmentId  INT IDENTITY(1,1) CONSTRAINT PK_ReferralTreatment PRIMARY KEY,
        ReferralId           INT NOT NULL CONSTRAINT FK_RefTreatment_Referral REFERENCES Referral(ReferralId),
        TreatmentCodeId      INT NOT NULL CONSTRAINT FK_RefTreatment_TreatmentCode REFERENCES TreatmentCode(TreatmentCodeId),
        DurationQuarters     INT NOT NULL CONSTRAINT CK_RefTreatment_Duration CHECK (DurationQuarters > 0),
        Note                 NVARCHAR(1000) NULL,
        Status               NVARCHAR(20) NOT NULL CONSTRAINT DF_RefTreatment_Status DEFAULT 'Open'
                             CONSTRAINT CK_RefTreatment_Status CHECK (Status IN ('Open','Scheduled','Completed','Cancelled','Closed'))
    );
END
GO

-- ============================================================================
-- 6. APPOINTMENTS & CONFLICT VALIDATION
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Appointment' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Appointment (
        AppointmentId          INT IDENTITY(1,1) CONSTRAINT PK_Appointment PRIMARY KEY,
        ReferralTreatmentId    INT NULL CONSTRAINT FK_Appointment_RefTreatment REFERENCES ReferralTreatment(ReferralTreatmentId),
        PatientId              INT NOT NULL CONSTRAINT FK_Appointment_Patient REFERENCES Patient(PatientId),
        SpecialistId           INT NOT NULL CONSTRAINT FK_Appointment_Specialist REFERENCES Specialist(SpecialistId),
        FollowUpAppointmentId  INT NULL CONSTRAINT FK_Appointment_FollowUpId REFERENCES Appointment(AppointmentId),
        SpecialtyId            INT NOT NULL CONSTRAINT FK_Appointment_Specialty REFERENCES Specialty(SpecialtyId),
        StartTime              DATETIME2(0) NOT NULL,
        DurationQuarters       INT NOT NULL CONSTRAINT CK_Appointment_Duration CHECK (DurationQuarters > 0),
        EndTime                AS DATEADD(MINUTE, DurationQuarters * 15, StartTime) PERSISTED,
        Status                 NVARCHAR(20) NOT NULL CONSTRAINT DF_Appointment_Status DEFAULT 'Not completed'
                               CONSTRAINT CK_Appointment_Status CHECK (Status IN ('Not completed','Completed','No show','Cancelled')),
        CreatedAt              DATETIME2 NOT NULL CONSTRAINT DF_Appointment_CreatedAt DEFAULT dbo.GetLocalTime(),
        CreatedByUserId        INT NOT NULL CONSTRAINT FK_Appointment_CreatedBy REFERENCES AppUser(UserId),
        CancelledAt            DATETIME2 NULL,
        CancelledByUserId      INT NULL CONSTRAINT FK_Appointment_CancelledBy REFERENCES AppUser(UserId),
        CONSTRAINT CK_Appointment_NoSelfFollowUp CHECK (FollowUpAppointmentId IS NULL OR FollowUpAppointmentId <> AppointmentId),
        CONSTRAINT CK_Appointment_Quarter CHECK (DATEPART(MINUTE, StartTime) % 15 = 0 AND DATEPART(SECOND, StartTime) = 0),
        CONSTRAINT CK_Appointment_CancelledConsistent CHECK (
            (Status = 'Cancelled' AND CancelledAt IS NOT NULL AND CancelledByUserId IS NOT NULL)
        OR (Status <> 'Cancelled' AND CancelledAt IS NULL AND CancelledByUserId IS NULL))
    );
    CREATE INDEX IX_Appointment_Specialist_Time ON Appointment(SpecialistId, StartTime) WHERE CancelledAt IS NULL;
    CREATE INDEX IX_Appointment_Patient ON Appointment(PatientId, StartTime);
    CREATE INDEX IX_Appointment_EndTime ON Appointment(SpecialistId, EndTime) WHERE CancelledAt IS NULL;
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'AppointmentTreatment' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE AppointmentTreatment (
        AppointmentTreatmentId    INT IDENTITY(1,1) CONSTRAINT PK_AppointmentTreatment PRIMARY KEY,
        AppointmentId             INT NOT NULL CONSTRAINT FK_ApptTreatment_Appointment REFERENCES Appointment(AppointmentId),
        TreatmentCodeId           INT NOT NULL CONSTRAINT FK_ApptTreatment_TreatmentCode REFERENCES TreatmentCode(TreatmentCodeId),
        IsExtra                   BIT NOT NULL CONSTRAINT DF_ApptTreatment_IsExtra DEFAULT 0,
        AddedByUserId             INT NOT NULL CONSTRAINT FK_ApptTreatment_AppUser REFERENCES AppUser(UserId),
        AddedAt                   DATETIME2 NOT NULL CONSTRAINT DF_ApptTreatment_AddedAt DEFAULT dbo.GetLocalTime(),
        Note                      NVARCHAR(1000) NULL
    );
END
GO

-- ============================================================================
-- 7. MEDICAL RECORDS & ACCESS
-- ============================================================================

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'PatientMedication' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE PatientMedication (
        MedicationId       INT IDENTITY(1,1) CONSTRAINT PK_PatientMedication PRIMARY KEY,
        PatientId          INT NOT NULL CONSTRAINT FK_PatientMedication_Patient REFERENCES Patient(PatientId),
        MedicationName     NVARCHAR(150) NOT NULL,
        Dosage             NVARCHAR(50) NOT NULL,
        Frequency          NVARCHAR(50) NOT NULL,
        IsActive           BIT NOT NULL CONSTRAINT DF_PatientMedication_IsActive DEFAULT 1,
        PrescribedAt       DATETIME2 NOT NULL CONSTRAINT DF_PatientMedication_PrescribedAt DEFAULT dbo.GetLocalTime(),
        StoppedAt          DATETIME2 NULL,
        CreatedByUserId    INT NOT NULL CONSTRAINT FK_PatientMedication_CreatedBy REFERENCES AppUser(UserId),
        StoppedByUserId    INT NULL CONSTRAINT FK_PatientMedication_StoppedBy REFERENCES AppUser(UserId)
    );

    CREATE INDEX IX_PatientMedication_PatientActive ON PatientMedication(PatientId, IsActive);
END;
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'PatientAllergy' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE PatientAllergy (
        AllergyId          INT IDENTITY(1,1) CONSTRAINT PK_PatientAllergy PRIMARY KEY,
        PatientId          INT NOT NULL CONSTRAINT FK_PatientAllergy_Patient REFERENCES Patient(PatientId),
        Substance          NVARCHAR(150) NOT NULL, -- Bijv. Penicilline, Pinda
        Severity           NVARCHAR(30) NULL,      -- Bijv. Mild, Matig, Ernstig
        RegisteredAt       DATETIME2 NOT NULL CONSTRAINT DF_PatientAllergy_RegAt DEFAULT dbo.GetLocalTime(),
        CreatedByUserId    INT NOT NULL CONSTRAINT FK_PatientAllergy_CreatedBy REFERENCES AppUser(UserId)
    );

    CREATE INDEX IX_PatientAllergy_Patient ON PatientAllergy(PatientId);
END;
GO
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'RecordAccess' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE RecordAccess (
        RecordAccessId  INT IDENTITY(1,1) CONSTRAINT PK_RecordAccess PRIMARY KEY,
        PatientId       INT NOT NULL CONSTRAINT FK_RecordAccess_Patient REFERENCES Patient(PatientId),
        UserId          INT NOT NULL CONSTRAINT FK_RecordAccess_AppUser REFERENCES AppUser(UserId),
        GrantedAt       DATETIME2 NOT NULL CONSTRAINT DF_RecordAccess_GrantedAt DEFAULT dbo.GetLocalTime(),
        GrantedVia      NVARCHAR(20) NOT NULL
                        CONSTRAINT CK_RecordAccess_Via CHECK (GrantedVia IN ('Patient','Appointment','Referral','Practice')),
        RevokedAt       DATETIME2 NULL
    );
    CREATE UNIQUE INDEX UX_RecordAccess_Active ON RecordAccess(PatientId, UserId) WHERE RevokedAt IS NULL;
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'RecordItem' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE RecordItem (
        RecordItemId           INT IDENTITY(1,1) CONSTRAINT PK_RecordItemId PRIMARY KEY,
        PatientId              INT NOT NULL CONSTRAINT FK_RecordItem_Patient REFERENCES Patient(PatientId),
        Type                   NVARCHAR(30) NOT NULL
                               CONSTRAINT CK_RecordItem_Type CHECK (Type IN ('Diagnosis','TestResult','TreatmentReport','Document')),
        Title                  NVARCHAR(200) NOT NULL,
        Content                NVARCHAR(MAX) NULL,
        FileName               NVARCHAR(255) NULL,
        FileType               NVARCHAR(50) NULL,
        FileSizeBytes          BIGINT NULL,
        FileContent            VARBINARY(MAX) NULL,
        AppointmentId          INT NULL CONSTRAINT FK_RecordItem_Appointment REFERENCES Appointment(AppointmentId),
        CreatedByUserId        INT NOT NULL CONSTRAINT FK_RecordItem_AppUser REFERENCES AppUser(UserId),
        CreatedAt              DATETIME2 NOT NULL CONSTRAINT DF_RecordItem_CreatedAt DEFAULT dbo.GetLocalTime()
    );
    CREATE INDEX IX_RecordItem_Patient ON RecordItem(PatientId, CreatedAt);
END
GO

-- ============================================================================
-- 8. CLAIMS & INVOICES
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Claim' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Claim (
        ClaimId               INT IDENTITY(1,1) CONSTRAINT PK_Claim PRIMARY KEY,
        AppointmentId         INT NOT NULL CONSTRAINT UQ_Claim_Appointment UNIQUE
                              CONSTRAINT FK_Claim_Appointment REFERENCES Appointment(AppointmentId),
        PatientId             INT NOT NULL CONSTRAINT FK_Claim_Patient REFERENCES Patient(PatientId),
        HealthInsurerId       INT NULL CONSTRAINT FK_Claim_HealthInsurer REFERENCES HealthInsurer(HealthInsurerId),
        PolicyNumber          NVARCHAR(50) NULL,
        TotalAmount           DECIMAL(10,2) NOT NULL CONSTRAINT CK_Claim_Total CHECK (TotalAmount >= 0),
        Status                NVARCHAR(30) NOT NULL CONSTRAINT DF_Claim_Status DEFAULT 'Created'
                              CONSTRAINT CK_Claim_Status CHECK (Status IN ('Created','Submitted','Approved','Partially reimbursed','Rejected')),
        CreatedAt             DATETIME2 NOT NULL CONSTRAINT DF_Claim_CreatedAt DEFAULT dbo.GetLocalTime(),
        CreatedByUserId       INT NOT NULL CONSTRAINT FK_Claim_AppUser REFERENCES AppUser(UserId),
        SubmittedAt           DATETIME2 NULL
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ClaimLine' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE ClaimLine (
        ClaimLineId                  INT IDENTITY(1,1) CONSTRAINT PK_ClaimLine PRIMARY KEY,
        ClaimId                      INT NOT NULL CONSTRAINT FK_ClaimLine_Claim REFERENCES Claim(ClaimId),
        AppointmentTreatmentId       INT NOT NULL CONSTRAINT FK_ClaimLine_ApptTreatment REFERENCES AppointmentTreatment(AppointmentTreatmentId),
        CareCode                     NVARCHAR(30) NOT NULL,
        Description                  NVARCHAR(255) NOT NULL,
        Specialty                    NVARCHAR(100) NOT NULL,
        Amount                       DECIMAL(10,2) NOT NULL CONSTRAINT CK_ClaimLine_Amount CHECK (Amount >= 0),
        Status                       NVARCHAR(30) NOT NULL CONSTRAINT DF_ClaimLine_Status DEFAULT 'Created'
                                     CONSTRAINT CK_ClaimLine_Status CHECK (Status IN ('Created','Submitted','Approved','Partially reimbursed','Rejected')),
        ReimbursementPercentage      DECIMAL(5,2) NULL CONSTRAINT CK_ClaimLine_Pct CHECK (ReimbursementPercentage BETWEEN 0 AND 100),
        Reason                       NVARCHAR(500) NULL
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Invoice' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Invoice (
        InvoiceId            INT IDENTITY(1,1) CONSTRAINT PK_Invoice PRIMARY KEY,
        PatientId            INT NOT NULL CONSTRAINT FK_Invoice_Patient REFERENCES Patient(PatientId),
        ClaimId              INT NULL CONSTRAINT FK_Invoice_Claim REFERENCES Claim(ClaimId),
        AppointmentId        INT NULL CONSTRAINT FK_Invoice_Appointment REFERENCES Appointment(AppointmentId),
        Amount               DECIMAL(10,2) NOT NULL CONSTRAINT CK_Invoice_Amount CHECK (Amount > 0),
        Status               NVARCHAR(10) NOT NULL CONSTRAINT DF_Invoice_Status DEFAULT 'Open'
                             CONSTRAINT CK_Invoice_Status CHECK (Status IN ('Open','Paid')),
        CreatedAt            DATETIME2 NOT NULL CONSTRAINT DF_Invoice_CreatedAt DEFAULT dbo.GetLocalTime(),
        PaymentTermDays      INT NOT NULL,
        DueDate              DATE NOT NULL,
        PaidAt               DATETIME2 NULL,
        CONSTRAINT CK_Invoice_Source CHECK (ClaimId IS NOT NULL OR AppointmentId IS NOT NULL)
    );
    CREATE INDEX IX_Invoice_Open ON Invoice(Status, DueDate);
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'InvoiceLine' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE InvoiceLine (
        InvoiceLineId  INT IDENTITY(1,1) CONSTRAINT PK_InvoiceLine PRIMARY KEY,
        InvoiceId      INT NOT NULL CONSTRAINT FK_InvoiceLine_Invoice REFERENCES Invoice(InvoiceId),
        ClaimLineId    INT NULL CONSTRAINT FK_InvoiceLine_ClaimLine REFERENCES ClaimLine(ClaimLineId),
        Description    NVARCHAR(255) NOT NULL,
        Amount         DECIMAL(10,2) NOT NULL CONSTRAINT CK_InvoiceLine_Amount CHECK (Amount > 0)
    );
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'InvoiceReminder' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE InvoiceReminder (
        InvoiceReminderId    INT IDENTITY(1,1) CONSTRAINT PK_InvoiceReminder PRIMARY KEY,
        InvoiceId            INT NOT NULL CONSTRAINT FK_InvoiceReminder_Invoice REFERENCES Invoice(InvoiceId),
        Type                 NVARCHAR(20) NOT NULL
                             CONSTRAINT CK_InvoiceReminder_Type CHECK (Type IN ('Reminder','FinalNotice','CollectionNotice')),
        SentAt               DATETIME2 NOT NULL CONSTRAINT DF_InvoiceReminder_SentAt DEFAULT dbo.GetLocalTime(),
        SentByUserId         INT NOT NULL CONSTRAINT FK_InvoiceReminder_AppUser REFERENCES AppUser(UserId),
        NewDueDate           DATE NULL
    );
END
GO

-- ============================================================================
-- 9. NOTIFICATIONS & AUDIT TRAIL
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'Notification' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE Notification (
        NotificationId    INT IDENTITY(1,1) CONSTRAINT PK_Notification PRIMARY KEY,
        UserId            INT NOT NULL CONSTRAINT FK_Notification_AppUser REFERENCES AppUser(UserId),
        Type              NVARCHAR(50) NOT NULL,
        Channel           NVARCHAR(10) NOT NULL CONSTRAINT CK_Notification_Channel CHECK (Channel IN ('Email','Portal')),
        Subject           NVARCHAR(200) NOT NULL,
        Body              NVARCHAR(MAX) NOT NULL,
        ScheduledFor      DATETIME2 NOT NULL CONSTRAINT DF_Notification_ScheduledFor DEFAULT dbo.GetLocalTime(),
        SentAt            DATETIME2 NULL,
        ReadAt            DATETIME2 NULL,
        AppointmentId     INT NULL CONSTRAINT FK_Notification_Appointment REFERENCES Appointment(AppointmentId),
        InvoiceId         INT NULL CONSTRAINT FK_Notification_Invoice REFERENCES Invoice(InvoiceId),
        ReferralId        INT NULL CONSTRAINT FK_Notification_Referral REFERENCES Referral(ReferralId)
    );
    CREATE INDEX IX_Notification_Pending ON Notification(ScheduledFor) WHERE SentAt IS NULL;
END
GO

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'AuditLog' AND schema_id = SCHEMA_ID('dbo'))
BEGIN
    CREATE TABLE AuditLog (
        AuditLogId           BIGINT IDENTITY(1,1) CONSTRAINT PK_AuditLog PRIMARY KEY,
        Timestamp            DATETIME2 NOT NULL CONSTRAINT DF_AuditLog_Timestamp DEFAULT dbo.GetLocalTime(),
        UserId               INT NULL CONSTRAINT FK_AuditLog_AppUser REFERENCES AppUser(UserId),
        EnteredUsername      NVARCHAR(256) NULL,
        PatientId            INT NULL CONSTRAINT FK_AuditLog_Patient REFERENCES Patient(PatientId),
        ActionType           NVARCHAR(20) NOT NULL
                             CONSTRAINT CK_AuditLog_Action CHECK (ActionType IN ('Login','LoginFailed','Read','Create','Update','Delete')),
        Entity               NVARCHAR(100) NULL,
        EntityId             BIGINT NULL,
        Details              NVARCHAR(MAX) NULL
    );
    CREATE INDEX IX_AuditLog_Timestamp ON AuditLog(Timestamp);
    CREATE INDEX IX_AuditLog_Patient ON AuditLog(PatientId, Timestamp);
END
GO

-- ============================================================================
-- 10. CUSTOM FUNCTIONS & BUSINESS TRIGGERS
-- ============================================================================
/* ---------------------------------------------------------------------------
   The role of the current user (replaces every use of UserRole)
      The application sets, for every opened connection:

   --------------------------------------------------------------------------- */
-- Dutch BSN validation (Elfproef)
CREATE OR ALTER FUNCTION dbo.checkBsn
(
    @bsnInput VARCHAR(10)
)
RETURNS BIT
AS
BEGIN
    DECLARE @bsn VARCHAR(9) = RIGHT(REPLICATE('0', 9) + ISNULL(RTRIM(LTRIM(@bsnInput)), ''), 9);

    IF LEN(@bsn) <> 9
       OR @bsn NOT LIKE '[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]'
       OR @bsn = '000000000'
    BEGIN
        RETURN 0;
    END

    DECLARE @Sum INT;

    SET @Sum =
          (SUBSTRING(@bsn, 1, 1) * 9)
        + (SUBSTRING(@bsn, 2, 1) * 8)
        + (SUBSTRING(@bsn, 3, 1) * 7)
        + (SUBSTRING(@bsn, 4, 1) * 6)
        + (SUBSTRING(@bsn, 5, 1) * 5)
        + (SUBSTRING(@bsn, 6, 1) * 4)
        + (SUBSTRING(@bsn, 7, 1) * 3)
        + (SUBSTRING(@bsn, 8, 1) * 2)
        + (SUBSTRING(@bsn, 9, 1) * -1);

    IF @Sum % 11 = 0
        RETURN 1;

    RETURN 0;
END
GO

CREATE OR ALTER TRIGGER TR_Patient_CheckBsn
ON Patient
AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    -- If anonymizing skip trigger
    IF CAST(SESSION_CONTEXT(N'IsAnonymizing') AS INT) = 1
        RETURN;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        WHERE dbo.checkBsn(i.Bsn) = 0
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50004, 'Validation error: The provided BSN is invalid according to the Dutch elfproef.', 1;
    END
END;
GO

-- Prevent appointment overlap & scheduling during unavailability
CREATE OR ALTER TRIGGER TR_Appointment_NoOverlap ON Appointment AFTER INSERT, UPDATE AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN Appointment a
          ON a.SpecialistId = i.SpecialistId
         AND a.AppointmentId <> i.AppointmentId
         AND a.CancelledAt IS NULL
         AND a.StartTime < i.EndTime
         AND a.EndTime  > i.StartTime
        WHERE i.CancelledAt IS NULL
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50002, 'Scheduling conflict: the specialist already has an appointment in this time slot.', 1;
    END;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN SpecialistUnavailability u
          ON u.SpecialistId = i.SpecialistId
         AND u.FromTime < i.EndTime
         AND u.ToTime   > i.StartTime
        WHERE i.CancelledAt IS NULL
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50003, 'Scheduling conflict: the specialist is unavailable in this time slot.', 1;
    END;
END;
GO

-- When a patient revokes access from a specialist, cancel any upcoming scheduled appointments
-- with that specialist and reopen the associated referral treatment.
CREATE OR ALTER TRIGGER TR_RecordAccess_OnRevoke
ON dbo.RecordAccess
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM Security.CurrentUserRole WHERE RoleName = 'Patient') RETURN;
    -- Prevent infinite trigger loops if Appointment cancellation also updates RecordAccess
    IF TRIGGER_NESTLEVEL() > 1 RETURN;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN deleted d ON d.RecordAccessId = i.RecordAccessId
        WHERE i.RevokedAt IS NOT NULL AND d.RevokedAt IS NULL
    )
    BEGIN
        DECLARE @Now DATETIME2 = dbo.GetLocalTime();

        -- 1. Reopen the referral treatments linked to the appointments that are about to be cancelled
        UPDATE rt
        SET rt.Status = 'Open'
        FROM dbo.ReferralTreatment rt
        JOIN dbo.Appointment a ON a.ReferralTreatmentId = rt.ReferralTreatmentId
        JOIN dbo.Specialist s ON s.SpecialistId = a.SpecialistId
        JOIN inserted i ON i.PatientId = a.PatientId AND i.UserId = s.UserId
        JOIN deleted d ON d.RecordAccessId = i.RecordAccessId
        WHERE i.RevokedAt IS NOT NULL
          AND d.RevokedAt IS NULL
          AND a.Status = 'Scheduled'
          AND a.CancelledAt IS NULL;

        -- 2. Cancel all upcoming scheduled appointments with that specialist
        UPDATE a
        SET
            a.Status = 'Cancelled',
            a.CancelledAt = @Now
        FROM dbo.Appointment a
        JOIN dbo.Specialist s ON s.SpecialistId = a.SpecialistId
        JOIN inserted i ON i.PatientId = a.PatientId AND i.UserId = s.UserId
        JOIN deleted d ON d.RecordAccessId = i.RecordAccessId
        WHERE i.RevokedAt IS NOT NULL
          AND d.RevokedAt IS NULL
          AND a.Status = 'Scheduled'
          AND a.CancelledAt IS NULL;
    END
END;
GO

CREATE OR ALTER TRIGGER TR_Patient_ImmutableIdentity ON dbo.Patient AFTER UPDATE AS
BEGIN
    SET NOCOUNT ON;

    -- Systeembeheerder mag BSN en DateOfBirth wél aanpassen (voor administratieve correcties)
    IF (UPDATE(Bsn) OR UPDATE(DateOfBirth))
       AND ISNULL(IS_MEMBER('GentleHealersJobs'), 0) = 0
       AND NOT EXISTS (SELECT 1 FROM Security.CurrentUserRole WHERE RoleName = 'SystemAdministrator')
       AND EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.PatientId = i.PatientId
                   WHERE i.Bsn <> d.Bsn OR i.DateOfBirth <> d.DateOfBirth)
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50007, 'Only the system administrator can change the BSN and date of birth of a patient.', 1;
    END

    IF UPDATE(PracticeId)
       AND ISNULL(IS_MEMBER('GentleHealersJobs'), 0) = 0
       AND NOT EXISTS (SELECT 1 FROM Security.CurrentUserRole WHERE RoleName = 'SystemAdministrator')
       AND EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.PatientId = i.PatientId
                   WHERE i.PracticeId <> d.PracticeId)
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50008, 'Only the system administrator can move a patient to another practice.', 1;
    END
END;
GO
-- Make AuditLog immutable
CREATE OR ALTER TRIGGER TR_AuditLog_Immutable ON AuditLog INSTEAD OF UPDATE, DELETE AS
BEGIN;
    THROW 50001, 'Audit logs cannot be changed or deleted.', 1;
END;
GO

-- ============================================================================
-- 11. ROW-LEVEL SECURITY (RLS) & PERMISSIONS
-- ============================================================================
IF NOT EXISTS (SELECT * FROM sys.schemas WHERE name = 'Security')
BEGIN
    EXEC('CREATE SCHEMA Security');
END
GO
CREATE OR ALTER VIEW Security.CurrentUserRole
WITH SCHEMABINDING
AS
SELECT r.Name AS RoleName
FROM dbo.AppUser u
JOIN dbo.Role r ON r.RoleId = u.RoleId
WHERE u.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT);
GO

/* ============================================================================
   RecordItem Security Policy
   ============================================================================ */
-- Filter predicate: Read access for the patient, an active record grant, or a GP from the patient's practice
CREATE OR ALTER FUNCTION Security.fn_RecordItemPredicate(@PatientId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM dbo.Patient p
            WHERE p.PatientId = @PatientId
              AND p.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        OR EXISTS (
            SELECT 1 FROM dbo.RecordAccess ra
            WHERE ra.PatientId = @PatientId
              AND ra.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
              AND ra.RevokedAt IS NULL
        )
        OR EXISTS (
            SELECT 1
            FROM dbo.Patient p
            JOIN dbo.GeneralPractitioner gp ON gp.PracticeId = p.PracticeId
            WHERE p.PatientId = @PatientId
              AND gp.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        );
GO
-- Write predicate: Only GeneralPractitioners, Specialists, or Nurses may add or modify items.
-- Patients can never add or change items, and only the original creator can modify an item.
CREATE OR ALTER FUNCTION Security.fn_RecordItemWritePredicate (@PatientId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN (
    SELECT 1 AS Allowed
    WHERE
        -- 1. Patiënt mag NOOIT toevoegen of wijzigen in medische dossiers/medicatie/allergieën
        NOT EXISTS (
            SELECT 1 FROM dbo.Patient p
            JOIN dbo.AppUser u ON u.UserId = p.UserId
            WHERE p.PatientId = @PatientId
              AND u.UserId = TRY_CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        AND
        (
            -- Nurse is always allowed to insert
            EXISTS (
                SELECT 1 FROM Security.CurrentUserRole c
                WHERE c.RoleName IN ('Nurse', 'SystemAdministrator')
            )
            OR
            -- every practitioner of the patients practice is allowed
            (
                EXISTS (
                    SELECT 1 FROM Security.CurrentUserRole c
                    WHERE c.RoleName = 'GeneralPractitioner'
                )
                AND EXISTS (
                    SELECT 1 FROM dbo.Patient p
                    JOIN dbo.GeneralPractitioner gp ON gp.GeneralPractitionerId = p.PracticeId
                    JOIN dbo.AppUser u ON u.UserId = gp.UserId
                    WHERE p.PatientId = @PatientId
                      AND u.UserId = TRY_CAST(SESSION_CONTEXT(N'UserId') AS INT)
                )
            )
            OR
            -- Specialist allowed if permission granted by patient
            (
                EXISTS (
                    SELECT 1 FROM Security.CurrentUserRole c
                    WHERE c.RoleName = 'Specialist'
                )
                AND EXISTS (
                    SELECT 1 FROM dbo.RecordAccess ra
                    JOIN dbo.AppUser u ON u.UserId = ra.UserId
                    WHERE ra.PatientId = @PatientId
                      AND u.UserId = TRY_CAST(SESSION_CONTEXT(N'UserId') AS INT)
                      AND ra.RevokedAt IS NULL
                )
            )
        )
);
GO
-- Bind the filter and block predicates to the RecordItem table
CREATE SECURITY POLICY Security.RecordItemPolicy
    ADD FILTER PREDICATE Security.fn_RecordItemPredicate(PatientId)            ON dbo.RecordItem,
    ADD BLOCK  PREDICATE Security.fn_RecordItemWritePredicate(CreatedByUserId) ON dbo.RecordItem AFTER INSERT,
    ADD BLOCK  PREDICATE Security.fn_RecordItemWritePredicate(CreatedByUserId) ON dbo.RecordItem BEFORE UPDATE,
    ADD BLOCK  PREDICATE Security.fn_RecordItemWritePredicate(CreatedByUserId) ON dbo.RecordItem AFTER UPDATE
WITH (STATE = ON);
GO

/* ---------------------------------------------------------------------------
   RecordAccess Security Policy
   --------------------------------------------------------------------------- */

CREATE OR ALTER FUNCTION Security.fn_RecordAccessPredicate(@PatientId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM dbo.Patient p
            WHERE p.PatientId = @PatientId
              AND p.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        OR EXISTS (
            SELECT 1 FROM Security.CurrentUserRole
            WHERE RoleName IN ('AdministrativeStaff', 'SystemAdministrator')
        );
GO

CREATE SECURITY POLICY Security.RecordAccessPolicy
    ADD FILTER PREDICATE Security.fn_RecordAccessPredicate(PatientId) ON dbo.RecordAccess,
    ADD BLOCK  PREDICATE Security.fn_RecordAccessPredicate(PatientId) ON dbo.RecordAccess AFTER INSERT,
    ADD BLOCK  PREDICATE Security.fn_RecordAccessPredicate(PatientId) ON dbo.RecordAccess AFTER UPDATE
WITH (STATE = ON);
GO
-- 2. Claim Security Policy

CREATE OR ALTER FUNCTION Security.fn_ClaimPredicate(@PatientId INT, @HealthInsurerId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM dbo.Patient p
            WHERE p.PatientId = @PatientId
              AND p.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        OR EXISTS (
            SELECT 1 FROM Security.CurrentUserRole
            WHERE RoleName IN ('AdministrativeStaff', 'SystemAdministrator')
        )
        OR EXISTS (
            SELECT 1
            FROM dbo.HealthInsurerUser hiu
            WHERE hiu.HealthInsurerId = @HealthInsurerId
              AND hiu.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        );
GO

CREATE SECURITY POLICY Security.ClaimPolicy
    ADD FILTER PREDICATE Security.fn_ClaimPredicate(PatientId, HealthInsurerId) ON dbo.Claim,
    ADD BLOCK  PREDICATE Security.fn_ClaimPredicate(PatientId, HealthInsurerId) ON dbo.Claim AFTER INSERT,
    ADD BLOCK  PREDICATE Security.fn_ClaimPredicate(PatientId, HealthInsurerId) ON dbo.Claim AFTER UPDATE
WITH (STATE = ON);
GO

-- 3. Patient Security Policy

CREATE OR ALTER FUNCTION Security.fn_PatientPredicate(@PatientId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM dbo.Patient p
            WHERE p.PatientId = @PatientId
              AND p.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        OR EXISTS (
            SELECT 1 FROM Security.CurrentUserRole
            WHERE RoleName IN ('AdministrativeStaff', 'SystemAdministrator', 'GeneralPractitioner', 'Specialist')
        )
        OR EXISTS (
            SELECT 1 FROM dbo.RecordAccess ra
            WHERE ra.PatientId = @PatientId
              AND ra.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
              AND ra.RevokedAt IS NULL
        );
GO

CREATE SECURITY POLICY Security.PatientPolicy
    ADD FILTER PREDICATE Security.fn_PatientPredicate(PatientId) ON dbo.Patient,
    ADD BLOCK  PREDICATE Security.fn_PatientPredicate(PatientId) ON dbo.Patient AFTER INSERT,
    ADD BLOCK  PREDICATE Security.fn_PatientPredicate(PatientId) ON dbo.Patient AFTER UPDATE
WITH (STATE = ON);
GO

-- 4. Invoice Security Policy

CREATE OR ALTER FUNCTION Security.fn_InvoicePredicate(@PatientId INT)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM dbo.Patient p
            WHERE p.PatientId = @PatientId
              AND p.UserId = CAST(SESSION_CONTEXT(N'UserId') AS INT)
        )
        OR EXISTS (
            SELECT 1 FROM Security.CurrentUserRole
            WHERE RoleName IN ('AdministrativeStaff', 'SystemAdministrator')
        );
GO

CREATE SECURITY POLICY Security.InvoicePolicy
    ADD FILTER PREDICATE Security.fn_InvoicePredicate(PatientId) ON dbo.Invoice,
    ADD BLOCK  PREDICATE Security.fn_InvoicePredicate(PatientId) ON dbo.Invoice AFTER INSERT,
    ADD BLOCK  PREDICATE Security.fn_InvoicePredicate(PatientId) ON dbo.Invoice AFTER UPDATE
WITH (STATE = ON);
GO

-- 5. AuditLog Security Policy

CREATE OR ALTER FUNCTION Security.fn_AuditLogPredicate()
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN
    SELECT 1 AS Allowed
    WHERE
        EXISTS (
            SELECT 1 FROM Security.CurrentUserRole
            WHERE RoleName = 'SystemAdministrator'
        );
GO

CREATE SECURITY POLICY Security.AuditLogPolicy
    ADD FILTER PREDICATE Security.fn_AuditLogPredicate() ON dbo.AuditLog
WITH (STATE = ON);
GO

-- Background jobs role referenced by the patient identity trigger.
CREATE ROLE GentleHealersJobs;
GRANT SELECT, INSERT, UPDATE TO GentleHealersJobs;
DENY UPDATE, DELETE ON dbo.AuditLog TO GentleHealersJobs;
GO

-- 12. REFERENCE DATA & CONFIGURATION SEEDS
-- ============================================================================
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'Patient')
    INSERT INTO Role (Name) VALUES ('Patient');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'GeneralPractitioner')
    INSERT INTO Role (Name) VALUES ('GeneralPractitioner');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'Specialist')
    INSERT INTO Role (Name) VALUES ('Specialist');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'Nurse')
    INSERT INTO Role (Name) VALUES ('Nurse');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'AdministrativeStaff')
    INSERT INTO Role (Name) VALUES ('AdministrativeStaff');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'SystemAdministrator')
    INSERT INTO Role (Name) VALUES ('SystemAdministrator');
IF NOT EXISTS (SELECT 1 FROM Role WHERE Name = 'HealthInsurer')
    INSERT INTO Role (Name) VALUES ('HealthInsurer');

-- Default Hospital Location & Opening Hours (09:00 - 17:00 Mon-Fri, closed weekends)
IF NOT EXISTS (SELECT 1 FROM [Location] WHERE Name = 'Ziekenhuis De Zachte Heelmeesters - Hoofdlocatie')
BEGIN
    INSERT INTO [Location] (Name, Street, HouseNumber, PostalCode, City)
    VALUES ('Ziekenhuis De Zachte Heelmeesters - Hoofdlocatie', 'Heelmeesterlaan', 1, '5684AA', 'Best');
END
GO

DECLARE @DefaultLocId INT = (SELECT TOP 1 LocationId FROM [Location]);
IF @DefaultLocId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM LocationOpeningHours WHERE LocationId = @DefaultLocId)
BEGIN
    INSERT INTO LocationOpeningHours (LocationId, DayOfWeek, OpeningTime, ClosingTime, IsClosed)
    VALUES
        (@DefaultLocId, 1, '09:00', '17:00', 0), -- Monday
        (@DefaultLocId, 2, '09:00', '17:00', 0), -- Tuesday
        (@DefaultLocId, 3, '09:00', '17:00', 0), -- Wednesday
        (@DefaultLocId, 4, '09:00', '17:00', 0), -- Thursday
        (@DefaultLocId, 5, '09:00', '17:00', 0), -- Friday
        (@DefaultLocId, 6, NULL, NULL, 1),       -- Saturday (closed by default)
        (@DefaultLocId, 7, NULL, NULL, 1);       -- Sunday (closed by default)
END
GO

-- System Settings
MERGE INTO Setting AS target
USING (VALUES
    ('MinBookingNoticeHours', '24', 'No online booking within this number of hours'),
    ('ChangeCancelNoticeHours', '48', 'Patient may change or cancel up to this many hours before the start without no-show fee'),
    ('ReferralValidityDays', '14', 'Number of days an open referral stays valid (2 weeks)'),
    ('PaymentTermDays', '28', 'Payment term in days for new invoices (4 weeks)'),
    ('MinDaysReminderToFinalNotice', '28', 'Minimum days between reminder and final notice (4 weeks)'),
    ('MaxUploadMB', '1024', 'Maximum upload file size in MB (1 GB, adjustable)'),
    ('AllowedFileTypes', 'pdf,jpg,jpeg,png,gif,bmp,webp,doc,docx,xls,xlsx,ppt,pptx', 'Allowed office automation and image file types'),
    ('RecordExportHeader', 'Ziekenhuis - De Zachte Heelmeesters', 'Official header on exported records')
) AS source (SettingKey, SettingValue, Description)
ON target.SettingKey = source.SettingKey
WHEN MATCHED THEN
    UPDATE SET SettingValue = source.SettingValue, Description = source.Description
WHEN NOT MATCHED THEN
    INSERT (SettingKey, SettingValue, Description) VALUES (source.SettingKey, source.SettingValue, source.Description);
GO

IF (SELECT COUNT(*) FROM sys.security_policies
    WHERE is_enabled = 1
      AND name IN ('RecordItemPolicy', 'RecordAccessPolicy', 'PatientPolicy', 'ClaimPolicy', 'InvoicePolicy', 'AuditLogPolicy')) <> 6
BEGIN;
    THROW 50099, 'Not all security policies are active. Check the errors above.', 1;
END
GO

-- Epic 4 test fixtures select an active, previously imported treatment code.
-- A disabled synthetic account supplies the import's foreign key without a password.
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @AdministratorRoleId int = (SELECT RoleId FROM dbo.Role WHERE Name = N'SystemAdministrator');
DECLARE @FixtureLocationId int = (SELECT LocationId FROM dbo.Location WHERE Name = N'Ziekenhuis De Zachte Heelmeesters - Hoofdlocatie');

INSERT INTO dbo.AppUser (RoleId, Email, FirstName, LastName, Status)
VALUES (@AdministratorRoleId, N'catalogue-fixture@example.invalid', N'Test', N'Catalogus', N'Inactive');

DECLARE @FixtureUserId int = CONVERT(int, SCOPE_IDENTITY());

INSERT INTO dbo.ImportBatch (Type, FileName, ImportedByUserId, [RowCount], Status)
VALUES (N'TreatmentCodes', N'synthetic-catalogue.csv', @FixtureUserId, 1, N'Succeeded');

DECLARE @FixtureBatchId int = CONVERT(int, SCOPE_IDENTITY());

INSERT INTO dbo.Specialty (Name, LocationId)
VALUES (N'Testspecialisme', @FixtureLocationId);

DECLARE @FixtureSpecialtyId int = CONVERT(int, SCOPE_IDENTITY());

INSERT INTO dbo.TreatmentCode (CareCode, Description, SpecialtyId, DurationQuarters, Cost, ImportBatchId)
VALUES (N'FIXTURE-CONSULT', N'Synthetisch testconsult', @FixtureSpecialtyId, 3, 35.00, @FixtureBatchId);

COMMIT TRANSACTION;
GO
