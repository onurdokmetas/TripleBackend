CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE TABLE "Users" (
        "Id" uuid NOT NULL,
        "GoogleSubject" character varying(255) NOT NULL,
        "Email" character varying(320) NOT NULL,
        "DisplayName" character varying(200),
        "PictureUrl" character varying(2048),
        "CreatedAt" timestamp with time zone NOT NULL,
        "LastSeenAt" timestamp with time zone NOT NULL,
        "TrialEndsAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Users" PRIMARY KEY ("Id")
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE TABLE "Subscriptions" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Platform" character varying(32) NOT NULL,
        "ProductId" character varying(255) NOT NULL,
        "OriginalTransactionId" character varying(255) NOT NULL,
        "PurchaseToken" character varying(4096),
        "Status" character varying(32) NOT NULL,
        "StartedAt" timestamp with time zone,
        "ExpiresAt" timestamp with time zone,
        "AutoRenewing" boolean NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Subscriptions" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Subscriptions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Subscriptions_Platform_OriginalTransactionId" ON "Subscriptions" ("Platform", "OriginalTransactionId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE INDEX "IX_Subscriptions_UserId_ExpiresAt" ON "Subscriptions" ("UserId", "ExpiresAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE INDEX "IX_Users_Email" ON "Users" ("Email");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    CREATE UNIQUE INDEX "IX_Users_GoogleSubject" ON "Users" ("GoogleSubject");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260809093739_InitialCreate') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260809093739_InitialCreate', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "GamesWon" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "RatedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "Rating" double precision NOT NULL DEFAULT 1500.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "RatingDeviation" double precision NOT NULL DEFAULT 350.0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "RatingVolatility" double precision NOT NULL DEFAULT 0.059999999999999998;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "SeriesDrawn" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "SeriesLost" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "SeriesPlayed" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "SeriesWon" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "Username" character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    ALTER TABLE "Users" ADD "UsernameNormalized" character varying(20);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE TABLE "Friendships" (
        "Id" uuid NOT NULL,
        "RequesterId" uuid NOT NULL,
        "AddresseeId" uuid NOT NULL,
        "Status" character varying(16) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "RespondedAt" timestamp with time zone,
        CONSTRAINT "PK_Friendships" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Friendships_Users_AddresseeId" FOREIGN KEY ("AddresseeId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Friendships_Users_RequesterId" FOREIGN KEY ("RequesterId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE TABLE "MatchSeries" (
        "Id" uuid NOT NULL,
        "PlayerAId" uuid NOT NULL,
        "PlayerBId" uuid NOT NULL,
        "GamesA" integer NOT NULL,
        "GamesB" integer NOT NULL,
        "HandsPlayed" integer NOT NULL,
        "ResultForA" character varying(8) NOT NULL,
        "EndReason" character varying(16) NOT NULL,
        "LeaverId" uuid,
        "StartedAt" timestamp with time zone NOT NULL,
        "EndedAt" timestamp with time zone NOT NULL,
        "RatingABefore" double precision NOT NULL,
        "RatingAAfter" double precision NOT NULL,
        "RatingBBefore" double precision NOT NULL,
        "RatingBAfter" double precision NOT NULL,
        CONSTRAINT "PK_MatchSeries" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_MatchSeries_Users_PlayerAId" FOREIGN KEY ("PlayerAId") REFERENCES "Users" ("Id") ON DELETE RESTRICT,
        CONSTRAINT "FK_MatchSeries_Users_PlayerBId" FOREIGN KEY ("PlayerBId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE INDEX "IX_Users_Rating_RatingDeviation" ON "Users" ("Rating", "RatingDeviation");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE UNIQUE INDEX "IX_Users_UsernameNormalized" ON "Users" ("UsernameNormalized") WHERE "UsernameNormalized" IS NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE INDEX "IX_Friendships_AddresseeId_Status" ON "Friendships" ("AddresseeId", "Status");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE UNIQUE INDEX "IX_Friendships_RequesterId_AddresseeId" ON "Friendships" ("RequesterId", "AddresseeId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE INDEX "IX_MatchSeries_PlayerAId_EndedAt" ON "MatchSeries" ("PlayerAId", "EndedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    CREATE INDEX "IX_MatchSeries_PlayerBId_EndedAt" ON "MatchSeries" ("PlayerBId", "EndedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260815140526_RatingsUsernamesAndFriends') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260815140526_RatingsUsernamesAndFriends', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260816164132_RemoveTrial') THEN
    ALTER TABLE "Users" DROP COLUMN "TrialEndsAt";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260816164132_RemoveTrial') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260816164132_RemoveTrial', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820211347_RefreshTokens') THEN
    CREATE TABLE "RefreshTokens" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "TokenHash" character varying(64) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ExpiresAt" timestamp with time zone NOT NULL,
        "RevokedAt" timestamp with time zone,
        "ReplacedBy" uuid,
        "FamilyId" uuid NOT NULL,
        CONSTRAINT "PK_RefreshTokens" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_RefreshTokens_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820211347_RefreshTokens') THEN
    CREATE INDEX "IX_RefreshTokens_FamilyId" ON "RefreshTokens" ("FamilyId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820211347_RefreshTokens') THEN
    CREATE UNIQUE INDEX "IX_RefreshTokens_TokenHash" ON "RefreshTokens" ("TokenHash");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820211347_RefreshTokens') THEN
    CREATE INDEX "IX_RefreshTokens_UserId" ON "RefreshTokens" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260820211347_RefreshTokens') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260820211347_RefreshTokens', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "Users" ADD "HandsDrawn" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "Users" ADD "HandsLost" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "Users" ADD "HandsPlayed" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "Users" ADD "HandsWon" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "MatchSeries" ADD "HandsWonA" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    ALTER TABLE "MatchSeries" ADD "HandsWonB" integer NOT NULL DEFAULT 0;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260823134803_HandCounts') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260823134803_HandCounts', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260909210753_Blocks') THEN
    CREATE TABLE "Blocks" (
        "Id" uuid NOT NULL,
        "BlockerId" uuid NOT NULL,
        "BlockedId" uuid NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Blocks" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Blocks_Users_BlockedId" FOREIGN KEY ("BlockedId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Blocks_Users_BlockerId" FOREIGN KEY ("BlockerId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260909210753_Blocks') THEN
    CREATE INDEX "IX_Blocks_BlockedId" ON "Blocks" ("BlockedId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260909210753_Blocks') THEN
    CREATE INDEX "IX_Blocks_BlockerId" ON "Blocks" ("BlockerId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260909210753_Blocks') THEN
    CREATE UNIQUE INDEX "IX_Blocks_BlockerId_BlockedId" ON "Blocks" ("BlockerId", "BlockedId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260909210753_Blocks') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260909210753_Blocks', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926132650_Reports') THEN
    CREATE TABLE "Reports" (
        "Id" uuid NOT NULL,
        "ReporterId" uuid NOT NULL,
        "ReportedId" uuid NOT NULL,
        "ReporterUsername" character varying(64),
        "ReportedUsername" character varying(64),
        "Source" character varying(16) NOT NULL,
        "SeriesId" uuid,
        "Chat" jsonb NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_Reports" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_Reports_Users_ReportedId" FOREIGN KEY ("ReportedId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_Reports_Users_ReporterId" FOREIGN KEY ("ReporterId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926132650_Reports') THEN
    CREATE INDEX "IX_Reports_ReportedId" ON "Reports" ("ReportedId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926132650_Reports') THEN
    CREATE INDEX "IX_Reports_ReporterId_ReportedId_CreatedAt" ON "Reports" ("ReporterId", "ReportedId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926132650_Reports') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260926132650_Reports', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926151222_ReportReviewed') THEN
    ALTER TABLE "Reports" ADD "ReviewedAt" timestamp with time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926151222_ReportReviewed') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260926151222_ReportReviewed', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    ALTER TABLE "Users" ADD "ChatMode" character varying(8) NOT NULL DEFAULT 'on';
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    CREATE TABLE "DirectMessages" (
        "Id" uuid NOT NULL,
        "SenderId" uuid NOT NULL,
        "RecipientId" uuid NOT NULL,
        "Text" character varying(200) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ReadAt" timestamp with time zone,
        CONSTRAINT "PK_DirectMessages" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_DirectMessages_Users_RecipientId" FOREIGN KEY ("RecipientId") REFERENCES "Users" ("Id") ON DELETE CASCADE,
        CONSTRAINT "FK_DirectMessages_Users_SenderId" FOREIGN KEY ("SenderId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    CREATE INDEX "IX_DirectMessages_CreatedAt" ON "DirectMessages" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    CREATE INDEX "IX_DirectMessages_RecipientId_ReadAt" ON "DirectMessages" ("RecipientId", "ReadAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    CREATE INDEX "IX_DirectMessages_SenderId_RecipientId_CreatedAt" ON "DirectMessages" ("SenderId", "RecipientId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260926170204_DirectMessages') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260926170204_DirectMessages', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927093846_UserCountry') THEN
    ALTER TABLE "Users" ADD "CountryCode" character varying(2);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927093846_UserCountry') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260927093846_UserCountry', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    ALTER TABLE "Users" ALTER COLUMN "GoogleSubject" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    ALTER TABLE "Users" ALTER COLUMN "Email" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    ALTER TABLE "Users" ADD "EmailNormalized" character varying(320);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE TABLE "UserLogins" (
        "Id" uuid NOT NULL,
        "UserId" uuid NOT NULL,
        "Provider" character varying(16) NOT NULL,
        "Subject" character varying(255) NOT NULL,
        "Email" character varying(320),
        "CreatedAt" timestamp with time zone NOT NULL,
        "LastUsedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_UserLogins" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_UserLogins_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE TABLE "UserPictures" (
        "UserId" uuid NOT NULL,
        "Token" character varying(32) NOT NULL,
        "ContentType" character varying(64) NOT NULL,
        "Data" bytea NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_UserPictures" PRIMARY KEY ("UserId"),
        CONSTRAINT "FK_UserPictures_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE UNIQUE INDEX "IX_Users_EmailNormalized" ON "Users" ("EmailNormalized");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE UNIQUE INDEX "IX_UserLogins_Provider_Subject" ON "UserLogins" ("Provider", "Subject");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE INDEX "IX_UserLogins_UserId" ON "UserLogins" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    CREATE UNIQUE INDEX "IX_UserPictures_Token" ON "UserPictures" ("Token");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN

    INSERT INTO "UserLogins" ("Id", "UserId", "Provider", "Subject", "Email", "CreatedAt", "LastUsedAt")
    SELECT gen_random_uuid(), "Id",
           CASE WHEN "GoogleSubject" LIKE 'dev|%' THEN 'dev' ELSE 'google' END,
           "GoogleSubject", "Email", "CreatedAt", "LastSeenAt"
    FROM "Users" WHERE "GoogleSubject" IS NOT NULL;

    UPDATE "Users" SET "EmailNormalized" = lower(btrim("Email"))
    WHERE "Email" IS NOT NULL AND "GoogleSubject" NOT LIKE 'dev|%';

    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927163150_UserLogins') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260927163150_UserLogins', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" DROP CONSTRAINT "FK_MatchSeries_Users_PlayerAId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" DROP CONSTRAINT "FK_MatchSeries_Users_PlayerBId";
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" ALTER COLUMN "PlayerBId" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" ALTER COLUMN "PlayerAId" DROP NOT NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" ADD CONSTRAINT "FK_MatchSeries_Users_PlayerAId" FOREIGN KEY ("PlayerAId") REFERENCES "Users" ("Id") ON DELETE SET NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    ALTER TABLE "MatchSeries" ADD CONSTRAINT "FK_MatchSeries_Users_PlayerBId" FOREIGN KEY ("PlayerBId") REFERENCES "Users" ("Id") ON DELETE SET NULL;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260927190840_AccountDeletion') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260927190840_AccountDeletion', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261003083817_ErrorReports') THEN
    CREATE TABLE "ErrorReports" (
        "Id" uuid NOT NULL,
        "UserId" uuid,
        "InstallId" character varying(64) NOT NULL,
        "Kind" character varying(32) NOT NULL,
        "Mode" character varying(32) NOT NULL,
        "Message" character varying(500) NOT NULL,
        "StackTrace" text,
        "State" jsonb NOT NULL,
        "Log" text,
        "AppVersion" character varying(32) NOT NULL,
        "Device" character varying(200) NOT NULL,
        "OccurredAt" timestamp with time zone,
        "CreatedAt" timestamp with time zone NOT NULL,
        "ReviewedAt" timestamp with time zone,
        CONSTRAINT "PK_ErrorReports" PRIMARY KEY ("Id"),
        CONSTRAINT "FK_ErrorReports_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261003083817_ErrorReports') THEN
    CREATE INDEX "IX_ErrorReports_CreatedAt" ON "ErrorReports" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261003083817_ErrorReports') THEN
    CREATE INDEX "IX_ErrorReports_InstallId_CreatedAt" ON "ErrorReports" ("InstallId", "CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261003083817_ErrorReports') THEN
    CREATE INDEX "IX_ErrorReports_UserId" ON "ErrorReports" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261003083817_ErrorReports') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261003083817_ErrorReports', '10.0.10');
    END IF;
END $EF$;
COMMIT;

START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261010140609_UsageDays') THEN
    CREATE TABLE "UsageDays" (
        "InstallId" character varying(64) NOT NULL,
        "Day" date NOT NULL,
        "Mode" character varying(16) NOT NULL,
        "Seconds" integer NOT NULL,
        "Entries" integer NOT NULL,
        "UserId" uuid,
        "AppVersion" character varying(32) NOT NULL,
        "CreatedAt" timestamp with time zone NOT NULL,
        "UpdatedAt" timestamp with time zone NOT NULL,
        CONSTRAINT "PK_UsageDays" PRIMARY KEY ("InstallId", "Day", "Mode"),
        CONSTRAINT "FK_UsageDays_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE SET NULL
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261010140609_UsageDays') THEN
    CREATE INDEX "IX_UsageDays_CreatedAt" ON "UsageDays" ("CreatedAt");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261010140609_UsageDays') THEN
    CREATE INDEX "IX_UsageDays_Day" ON "UsageDays" ("Day");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261010140609_UsageDays') THEN
    CREATE INDEX "IX_UsageDays_UserId" ON "UsageDays" ("UserId");
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261010140609_UsageDays') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261010140609_UsageDays', '10.0.10');
    END IF;
END $EF$;
COMMIT;

