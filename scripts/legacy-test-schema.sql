-- Test fixture only. Never apply to an existing database.
CREATE TABLE dbo.[cntContact] (
        [Id] bigint NOT NULL IDENTITY,
        [TenantId] uniqueidentifier NOT NULL,
        [LastActivityAt] datetime2 NULL,
        CONSTRAINT [PK_cntContact] PRIMARY KEY ([Id])
    );
CREATE TABLE dbo.[crmActivity] (
        [Id] bigint NOT NULL IDENTITY,
        [TenantId] uniqueidentifier NOT NULL,
        [ContactId] bigint NOT NULL,
        [Title] nvarchar(500) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [WebhookSent] bit NOT NULL,
        [NotificationCreated] bit NOT NULL,
        CONSTRAINT [PK_crmActivity] PRIMARY KEY ([Id])
    );