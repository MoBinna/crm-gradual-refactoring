-- Additive expansion for the sample legacy schema (bigint IDs, GUID tenants).
-- Preserve old flags. Run with a dedicated migration identity before application rollout.
-- SET LOCK_TIMEOUT bounds blocking; rerun after contention. Existing mismatched objects require manual review.
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 5000;
IF OBJECT_ID(N'dbo.crmActivity', N'U') IS NULL OR OBJECT_ID(N'dbo.cntContact', N'U') IS NULL
    THROW 51000, 'Expected legacy CRM tables are missing.', 1;
IF COL_LENGTH('dbo.crmActivity', 'WebhookSent') IS NULL OR COL_LENGTH('dbo.crmActivity', 'NotificationCreated') IS NULL
    THROW 51000, 'Legacy processing flags are missing.', 1;
IF COL_LENGTH('dbo.crmActivity', 'RequestKey') IS NULL
    ALTER TABLE dbo.crmActivity ADD RequestKey nvarchar(128) NULL;
GO
IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO
IF OBJECT_ID(N'dbo.crmActivityProcessingState', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[crmActivityProcessingState] (
        [TenantId] uniqueidentifier NOT NULL,
        [ActivityId] bigint NOT NULL,
        [Kind] nvarchar(32) NOT NULL,
        [Status] nvarchar(32) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_crmActivityProcessingState] PRIMARY KEY ([TenantId], [ActivityId], [Kind])
    );
END;
GO
IF OBJECT_ID(N'dbo.crmNotification', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[crmNotification] (
        [Id] bigint NOT NULL IDENTITY,
        [TenantId] uniqueidentifier NOT NULL,
        [ActivityId] bigint NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_crmNotification] PRIMARY KEY ([Id])
    );
END;
GO
IF OBJECT_ID(N'dbo.InboxState', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[InboxState] (
        [Id] bigint NOT NULL IDENTITY,
        [MessageId] uniqueidentifier NOT NULL,
        [ConsumerId] uniqueidentifier NOT NULL,
        [LockId] uniqueidentifier NOT NULL,
        [RowVersion] rowversion NULL,
        [Received] datetime2 NOT NULL,
        [ReceiveCount] int NOT NULL,
        [ExpirationTime] datetime2 NULL,
        [Consumed] datetime2 NULL,
        [Delivered] datetime2 NULL,
        [LastSequenceNumber] bigint NULL,
        CONSTRAINT [PK_InboxState] PRIMARY KEY ([Id]),
        CONSTRAINT [AK_InboxState_MessageId_ConsumerId] UNIQUE ([MessageId], [ConsumerId])
    );
END;
GO
IF OBJECT_ID(N'dbo.OutboxState', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[OutboxState] (
        [OutboxId] uniqueidentifier NOT NULL,
        [LockId] uniqueidentifier NOT NULL,
        [RowVersion] rowversion NULL,
        [Created] datetime2 NOT NULL,
        [Delivered] datetime2 NULL,
        [LastSequenceNumber] bigint NULL,
        CONSTRAINT [PK_OutboxState] PRIMARY KEY ([OutboxId])
    );
END;
GO
IF OBJECT_ID(N'dbo.OutboxMessage', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[OutboxMessage] (
        [SequenceNumber] bigint NOT NULL IDENTITY,
        [EnqueueTime] datetime2 NULL,
        [SentTime] datetime2 NOT NULL,
        [Headers] nvarchar(max) NULL,
        [Properties] nvarchar(max) NULL,
        [InboxMessageId] uniqueidentifier NULL,
        [InboxConsumerId] uniqueidentifier NULL,
        [OutboxId] uniqueidentifier NULL,
        [MessageId] uniqueidentifier NOT NULL,
        [ContentType] nvarchar(256) NOT NULL,
        [MessageType] nvarchar(max) NOT NULL,
        [Body] nvarchar(max) NOT NULL,
        [ConversationId] uniqueidentifier NULL,
        [CorrelationId] uniqueidentifier NULL,
        [InitiatorId] uniqueidentifier NULL,
        [RequestId] uniqueidentifier NULL,
        [SourceAddress] nvarchar(256) NULL,
        [DestinationAddress] nvarchar(256) NULL,
        [ResponseAddress] nvarchar(256) NULL,
        [FaultAddress] nvarchar(256) NULL,
        [ExpirationTime] datetime2 NULL,
        CONSTRAINT [PK_OutboxMessage] PRIMARY KEY ([SequenceNumber]),
        CONSTRAINT [FK_OutboxMessage_InboxState_InboxMessageId_InboxConsumerId] FOREIGN KEY ([InboxMessageId], [InboxConsumerId]) REFERENCES [InboxState] ([MessageId], [ConsumerId]),
        CONSTRAINT [FK_OutboxMessage_OutboxState_OutboxId] FOREIGN KEY ([OutboxId]) REFERENCES [OutboxState] ([OutboxId])
    );
END;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.cntContact') AND name = N'IX_cntContact_TenantId_Id')
    CREATE UNIQUE INDEX [IX_cntContact_TenantId_Id] ON [cntContact] ([TenantId], [Id]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.crmActivity') AND name = N'IX_crmActivity_TenantId_RequestKey')
    CREATE UNIQUE INDEX [IX_crmActivity_TenantId_RequestKey] ON [crmActivity] ([TenantId], [RequestKey]) WHERE [RequestKey] IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.crmNotification') AND name = N'IX_crmNotification_TenantId_ActivityId')
    CREATE UNIQUE INDEX [IX_crmNotification_TenantId_ActivityId] ON [crmNotification] ([TenantId], [ActivityId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.InboxState') AND name = N'IX_InboxState_Delivered')
    CREATE INDEX [IX_InboxState_Delivered] ON [InboxState] ([Delivered]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxMessage') AND name = N'IX_OutboxMessage_EnqueueTime')
    CREATE INDEX [IX_OutboxMessage_EnqueueTime] ON [OutboxMessage] ([EnqueueTime]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxMessage') AND name = N'IX_OutboxMessage_ExpirationTime')
    CREATE INDEX [IX_OutboxMessage_ExpirationTime] ON [OutboxMessage] ([ExpirationTime]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxMessage') AND name = N'IX_OutboxMessage_InboxMessageId_InboxConsumerId_SequenceNumber')
    CREATE UNIQUE INDEX [IX_OutboxMessage_InboxMessageId_InboxConsumerId_SequenceNumber] ON [OutboxMessage] ([InboxMessageId], [InboxConsumerId], [SequenceNumber]) WHERE [InboxMessageId] IS NOT NULL AND [InboxConsumerId] IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxMessage') AND name = N'IX_OutboxMessage_OutboxId_SequenceNumber')
    CREATE UNIQUE INDEX [IX_OutboxMessage_OutboxId_SequenceNumber] ON [OutboxMessage] ([OutboxId], [SequenceNumber]) WHERE [OutboxId] IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.OutboxState') AND name = N'IX_OutboxState_Created')
    CREATE INDEX [IX_OutboxState_Created] ON [OutboxState] ([Created]);
GO

IF OBJECT_ID(N'dbo.crmProcessingControl', N'U') IS NULL
    CREATE TABLE dbo.crmProcessingControl (Id int NOT NULL PRIMARY KEY, Owner nvarchar(16) NOT NULL);
IF NOT EXISTS (SELECT 1 FROM dbo.crmProcessingControl WHERE Id = 1)
    INSERT dbo.crmProcessingControl (Id, Owner) VALUES (1, 'Legacy');
GO
