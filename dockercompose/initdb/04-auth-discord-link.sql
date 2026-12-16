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
  PRIMARY KEY (`UserID`),
  UNIQUE KEY `DiscordUserID_UNIQUE` (`DiscordUserID`),
  KEY `TokenExpiresOnUTC_IDX` (`TokenExpiresOnUTC`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;
