# Remove legacy guest columns during the catalog cutover

The pre-release API and its clients can switch together during a planned editorial write pause. Once a restorable backup and the reconciled credits have been verified, drop `GuestName` and `GuestAvatarUrl` during that cutover because neither column can represent an ordered panel.

## Consequences

The previous application cannot run against the new schema. Recovery requires restoring a compatible backup and reconciling subsequent changes, including multi-guest credits that the previous schema cannot represent.
