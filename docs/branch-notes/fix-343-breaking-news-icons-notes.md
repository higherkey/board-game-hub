# Branch Notes: fix/343-breaking-news-icons

## 1. Discoveries & Deviations
- Script icons are embedded in `BreakingNewsScripts.json` and copied to the `BreakingNewsState` SignalR payload.
- Store Bootstrap Icons classes in `Icon` and add `ScriptIconClass`; keep the old emoji in `ScriptIcon` for existing clients.
- All 12 script icon names exist in the installed Bootstrap Icons 1.13.1 package.
- Full frontend suite: 1,039 passed; production build and Webcore audit passed.
- GitHub PR #357 backend build/tests and SonarCloud quality gate passed.
- SonarCloud's 10 annotations point to existing warnings outside this PR's changed lines.

## 2. Blockers & Risks (4a)
- Local `dotnet test` cannot start because of testhost permissions; GitHub CI passed the backend suite.

## 3. Quick Wins (4b)
- Replaced active script icons with Bootstrap classes, added a class field, preserved the legacy SignalR icon for older clients, and aligned fixtures.

## 4. Deferred Items (4c)
- None.
