# @inverted-tech/fragments

## 0.21.0

### Minor Changes

- Add MCP server and AI agent sign-in support
  - New `Authentication/OAuth` export with `OAuthClientRecord`, `AgentConnectionRecord` and the `OAuthInterface` service: list and delete OAuth clients (admin), list and revoke a user's agent connections or all of them (admin), and list and revoke your own agent connections
  - Settings: `McpPrivateRecord` (on/off and read-only switches, per-section abilities for CMS, comments and pages, rate limits, allowed browser origins and the OAuth redirect URI allow-list) and `McpOwnerRecord` (whether agents may publish or delete), saved with the new `ModifyMCPPrivateData` and `ModifyMCPOwnerData` RPCs
  - Audit log: new `ActionAgent*` actions (signed in, sign-in failed, token issued, client registered, client deleted, connection revoked), `TargetAgentClient` and `TargetAgentConnection` targets, and `AuditActor.AgentClientID`, which marks changes an AI agent made on a user's behalf
  - API client: endpoints for OAuth clients, agent connections and the MCP settings
  - Validation: the OAuth messages are now registered with the protovalidate validator

## 0.20.1

### Patch Changes

- Automated patch bump

## 0.20.0

### Minor Changes

- cb1fae4: Add membership dashboard: membership report (WoW/MoM, churn/retention, tiers, custom ranges), member list and history, and Excel exports

## 0.19.0

### Minor Changes

- Add previous-year comparison to Paid Subscriptions report

## 0.18.0

### Minor Changes

- Add "Paid Subscriptions" rpc

## 0.17.1

### Patch Changes

- Automated patch bump

## 0.17.0

### Minor Changes

- Add Fortis Update Classes

## 0.16.0

### Minor Changes

- Add Retry for failed payments

## 0.15.0

### Minor Changes

- Add Reset/Forgot Password

## 0.14.0

### Minor Changes

- Restructure Careers

## 0.13.0

### Minor Changes

- Add PaymentInfo Fields In SubscriptionRecord

## 0.12.9

### Patch Changes

- Add Series KPIs to subs

## 0.12.8

### Patch Changes

- Add Update Card To Stripe

## 0.12.7

### Patch Changes

- Rebuild

## 0.12.6

### Patch Changes

- Change Written HtmlBody validation on CreateContentRequest

## 0.12.5

### Patch Changes

- Change ChannelID validation on CreateContentRequest

## 0.12.4

### Patch Changes

- Add FirstName/LastName to UserSearchRecord

## 0.12.3

### Patch Changes

- Automated patch bump

## 0.12.2

### Patch Changes

- Fix generation issue

## 0.12.1

### Patch Changes

- Update consumer importss

## 0.12.0

### Minor Changes

- Added Product Service Protos

## 0.11.3

### Patch Changes

- Remove MicrosoftID from ModifyOtherUser fields, Add ModifyOtherUserAuthProviders

## 0.11.2

### Patch Changes

- Add MicrosoftID to ModifyOtherUser fields

## 0.11.1

### Patch Changes

- Add Protovalidate to ModifyOwnUser

## 0.11.0

### Minor Changes

- Add helper function for api calls
- Add builder for API urls tied to the Inverted Tech API

## 0.10.9

### Patch Changes

- Add AdminListCareers

## 0.10.8

### Patch Changes

- Add Validation To Careers

## 0.10.7

### Patch Changes

- Add Careers

## 0.10.6

### Patch Changes

- Add Dashboard To Package.json

## 0.10.5

### Patch Changes

- Add Dashboard protos for admin kpis

## 0.10.4

### Patch Changes

- Slim Down AuditLog Changes Fields

## 0.10.3

### Patch Changes

- Add AuditLog protos

## 0.10.2

### Patch Changes

- Add AdminCreateUser

## 0.10.1

### Patch Changes

- Added Field Validation To New FirstName, LastName, and PostalCode Fields in CreateUser

## 0.10.0

### Minor Changes

- Unify Remaining Service Level Error Protos for Generic Error Proto

## 0.9.2

### Patch Changes

- Add Error Proto To Content and Asset Services

## 0.9.1

### Patch Changes

- Add Error Proto To Package Export

## 0.9.0

### Minor Changes

- Unify Auth Error Protos With New Generic Error Proto

## 0.8.0

### Minor Changes

- Automated minor bump

## 0.7.2

### Patch Changes

- Automated patch bump

## 0.7.1

### Patch Changes

- Automated patch bump

## 0.7.0

### Minor Changes

- Automated minor bump

## 0.6.1

### Patch Changes

- Automated patch bump

## 0.6.0

### Minor Changes

- Automated minor bump

## 0.5.1

### Patch Changes

- Automated patch bump

## 0.5.0

### Minor Changes

- Automated minor bump

## 0.4.0

### Minor Changes

- Automated minor bump

## 0.3.9

### Patch Changes

- Automated patch bump

## 0.3.8

### Patch Changes

- Automated patch bump

## 0.3.7

### Patch Changes

- Automated patch bump

## 0.3.6

### Patch Changes

- Automated patch bump

## 0.3.5

### Patch Changes

- Automated patch bump

## 0.3.4

### Patch Changes

- Automated patch bump

## 0.3.3

### Patch Changes

- Automated patch bump

## 0.3.2

### Patch Changes

- Automated patch bump

## 0.3.1

### Patch Changes

- Automated patch bump

## 0.3.0

### Minor Changes

- Automated minor bump
- Automated minor bump
