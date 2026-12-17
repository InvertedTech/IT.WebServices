USE tmpdata;

--
-- Table structure for table `Auth_DiscordLink`
--
-- One row per site user linked to a Discord account, and the reverse.
-- Tokens are encrypted by the Discord service before they are stored.
-- Discord only accepts tier updates made with the member's own access token,
-- so the refresh token is kept to get new access tokens later.
--

CREATE TABLE IF NOT EXISTS `Auth_DiscordLink` (
  `UserID` varchar(40) NOT NULL,
  `DiscordUserID` varchar(32) NOT NULL,
  `DiscordUserName` varchar(100) DEFAULT NULL,
  `LinkedOnUTC` datetime NOT NULL,
  `AccessTokenEnc` varbinary(1024) NOT NULL,
  `RefreshTokenEnc` varbinary(1024) NOT NULL,
  `TokenExpiresOnUTC` datetime NOT NULL,
  `PushedTier` smallint(5) unsigned DEFAULT NULL,
  `PushedOnUTC` datetime DEFAULT NULL,
  `PushedMemberSince` datetime DEFAULT NULL,
  `LastError` varchar(500) DEFAULT NULL,
  `BannedOnUTC` datetime DEFAULT NULL,
  PRIMARY KEY (`UserID`),
  UNIQUE KEY `DiscordUserID_UNIQUE` (`DiscordUserID`),
  KEY `TokenExpiresOnUTC_IDX` (`TokenExpiresOnUTC`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

--
-- Table structure for table `Auth_DiscordModAction`
--
-- One row per moderation action taken through the Discord bot: warnings, notes,
-- timeouts, kicks, bans, holds and their reversals. Action is DiscordModActionType.
-- A hold with no ReleasedOnUTC is still active; ChannelID is its hold channel.
-- UserID is the site account when the member was linked at the time.
--

CREATE TABLE IF NOT EXISTS `Auth_DiscordModAction` (
  `ID` varchar(40) NOT NULL,
  `DiscordUserID` varchar(32) NOT NULL,
  `UserID` varchar(40) DEFAULT NULL,
  `Action` tinyint(3) unsigned NOT NULL,
  `Reason` varchar(1000) DEFAULT NULL,
  `ModeratorDiscordID` varchar(32) NOT NULL,
  `CreatedOnUTC` datetime NOT NULL,
  `ExpiresOnUTC` datetime DEFAULT NULL,
  `ChannelID` varchar(32) DEFAULT NULL,
  `ReleasedOnUTC` datetime DEFAULT NULL,
  PRIMARY KEY (`ID`),
  KEY `DiscordUserID_CreatedOnUTC_IDX` (`DiscordUserID`, `CreatedOnUTC`),
  KEY `UserID_CreatedOnUTC_IDX` (`UserID`, `CreatedOnUTC`),
  KEY `Action_ReleasedOnUTC_IDX` (`Action`, `ReleasedOnUTC`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;
