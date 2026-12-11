USE tmpdata;

--
-- Table structure for table `Auth_OAuthClient`
--

CREATE TABLE IF NOT EXISTS `Auth_OAuthClient` (
  `ClientID` varchar(400) NOT NULL,
  `ClientName` varchar(200) NOT NULL,
  `RedirectUris` text NOT NULL,
  `CreatedOnUTC` datetime NOT NULL,
  `LastUsedOnUTC` datetime DEFAULT NULL,
  PRIMARY KEY (`ClientID`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

--
-- Table structure for table `Auth_OAuthCode`
--

CREATE TABLE IF NOT EXISTS `Auth_OAuthCode` (
  `CodeHash` varchar(64) NOT NULL,
  `ClientID` varchar(400) NOT NULL,
  `UserID` varchar(40) NOT NULL,
  `RedirectUri` varchar(2000) NOT NULL,
  `CodeChallenge` varchar(128) NOT NULL,
  `ExpiresOnUTC` datetime NOT NULL,
  `CreatedOnUTC` datetime NOT NULL,
  PRIMARY KEY (`CodeHash`),
  KEY `ExpiresOnUTC_IDX` (`ExpiresOnUTC`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;

--
-- Table structure for table `Auth_OAuthRefreshToken`
--

CREATE TABLE IF NOT EXISTS `Auth_OAuthRefreshToken` (
  `TokenHash` varchar(64) NOT NULL,
  `ConnectionID` varchar(40) NOT NULL,
  `ClientID` varchar(400) NOT NULL,
  `UserID` varchar(40) NOT NULL,
  `ConnectedOnUTC` datetime NOT NULL,
  `ExpiresOnUTC` datetime NOT NULL,
  `LastUsedOnUTC` datetime NOT NULL,
  PRIMARY KEY (`TokenHash`),
  UNIQUE KEY `ConnectionID_UNIQUE` (`ConnectionID`),
  KEY `UserID_IDX` (`UserID`),
  KEY `ClientID_IDX` (`ClientID`),
  KEY `ExpiresOnUTC_IDX` (`ExpiresOnUTC`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci;
