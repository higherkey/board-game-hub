# Branch Notes: ci/222-harden-workflows

> **Status:** in-review · **Next:** CI on the PR · **Updated:** 2026-11-29

## 1. Discoveries & Deviations
- Much of #222 was already done on dev: backend secrets go through `env:`, staging has no DEV fallback, deploys have `concurrency` and timeouts, `scripts/render-deploy.js` waits for `live` and smoke-tests `/health` and `/api/games`, Sonar uses `npm ci`, and the Supabase workflows are gone (PR 270).
- Left over and fixed here: the PR preview comment put the deploy URL and SHA straight into the github-script source, `auto-version` put `github.ref_name` into `run:`, five jobs had no timeout, two third-party actions were tag-pinned, there was no Dependabot or `.nvmrc`, and `sync-news` ran Node 20.
- `amannn/action-semantic-pull-request` is pinned to the commit `v5` points at today, so behavior is unchanged.

## 2. Blockers & Risks (4a)
- Same-named secrets per GitHub Environment (dropping the `_PROD/_STAGING/_DEV` suffix case) needs the secrets set up in each Environment first. That is a repo settings change for the owner, so it is not in this PR.

## 3. Quick Wins (4b)
- Dependabot groups GitHub Actions updates into one weekly PR into dev.

## 4. Deferred Items (4c)
- Drop the suffix case in `deploy-backend-render.yml` once the Environment secrets exist.
