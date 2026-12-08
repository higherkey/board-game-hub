# Contributing to Board Game Hub

Thank you for your interest in contributing to Board Game Hub! We are excited to build a community around this platform and appreciate your help in making it better.

## 🌟 How to Contribute

We welcome contributions of all types:
- **New Games**: Build your favorite board game on our platform.
- **Platform Features**: Improve room management, social features, or real-time performance.
- **UI/UX**: Help us polish the "Table" and "Hand" experiences.
- **Bug Fixes**: Help us keep the platform stable and performant.

## Submit Changes Through a Pull Request

The GitHub default branch is `main`, which represents production. Normal feature, bug-fix, documentation, and maintenance pull requests target `dev`; GitHub may preselect `main`, so check the base branch before opening a PR. Only release promotions and production hotfixes target `staging` or `main`.

External contributors should fork the repository, create a prefixed branch from the upstream `dev` branch, push that branch to their fork, and open a PR against `higherkey/board-game-hub:dev`. For example:

```sh
git clone https://github.com/<your-user>/board-game-hub.git
cd board-game-hub
git remote add upstream https://github.com/higherkey/board-game-hub.git
git fetch upstream
git switch --create feat/your-feature upstream/dev
```

After making and committing your changes, push the branch to your fork and open the PR with `dev` selected as its base. Include the relevant checks and review context in the PR description. See the branch, commit, and PR-title rules below before choosing a branch name or title.

## 🛠️ Developer Workflow & Automated Conventional Semantic Versioning

We follow **Automated Conventional Semantic Versioning** combining [SemVer 2.0.0](https://semver.org/), [Conventional Commits 1.0.0](https://www.conventionalcommits.org/), and a **Three-Tier Environment-Branch Release Train** (`dev` $\rightarrow$ `staging` $\rightarrow$ `main`). `main` is the GitHub default and production branch; `dev` is the integration branch and the base for normal contribution PRs. Version tagging and deployments are implemented by [`.github/workflows/auto-version.yml`](.github/workflows/auto-version.yml), [`.github/workflows/deploy-backend-render.yml`](.github/workflows/deploy-backend-render.yml), and [`.github/workflows/deploy-frontend-cloudflare.yml`](.github/workflows/deploy-frontend-cloudflare.yml).

### 1. Version Structure
Tags follow the standard SemVer format:
```text
v<MAJOR>.<MINOR>.<PATCH>[-<PRERELEASE>.<COUNTER>]
```

| Component | Description | Example |
|---|---|---|
| **MAJOR** | Breaking changes, architectural shifts, or incompatible API/DB modifications | `v1.0.0` |
| **MINOR** | Backwards-compatible features and functional enhancements | `v0.24.0` |
| **PATCH** | Backwards-compatible bug fixes and internal maintenance | `v0.24.1` |
| **PRERELEASE** | Environment identifier (`dev` for development, `rc` for staging release candidate) | `v0.24.0-dev.1` |
| **COUNTER** | Zero-indexed build/merge counter on the pre-release branch | `v0.24.0-dev.0`, `v0.24.0-dev.1` |

### 2. Feature Branches & Rapid Iteration
Create contribution branches from `dev` with descriptive prefixes:
- `feat/your-feature` (user-facing features)
- `fix/your-bug` (bug fixes)
- `chore/your-task` or `refactor/your-refactor` (internal plumbing, tests, and maintenance)

Normal contribution PRs merge into `dev`, where pushes produce development deployments and `-dev` pre-release tags. Conventional Commit messages determine the next semantic version; a `feat:` change takes precedence over `fix:` changes in the same release cycle. The repo's default branch remains `main`, so contributors must explicitly choose `dev` as the PR base.

### 3. Epic & Milestone Releases
- Features belonging to an Epic/Sprint are bundled on `dev`.
- Maintainers promote `dev` $\rightarrow$ `staging` for release-candidate testing. A push to `staging` tags the promoted dev version as `-rc` and deploys to staging.
- Maintainers promote `staging` $\rightarrow$ `main` for production. A push to `main` creates the stable version and deploys production; application changes also trigger the user-facing `/news` sync.
- After a promotion reaches `main`, maintainers merge `main` back into `dev` so the promoted history remains an ancestor of the integration branch. This is a history-sync PR with no new product changes. Current workflows do not open it automatically; its push to `dev` runs the dev workflows and does not deploy production.

### 4. Emergency Hotfixes
Critical production fixes branch from `main` as `hotfix/your-fix` and use a PR into `main`. After the fix ships, merge `main` into `dev` (and into `staging` if a release candidate is active) to carry the fix forward. The `main`-to-`dev` sync preserves history; it does not reverse the feature-to-release flow.

### CI and Deployment Behavior

- PR-title validation runs on pull requests. SonarCloud runs on pull requests and pushes to `dev`; it runs backend and frontend tests on every PR, while analysis and the quality gate run only when repository secrets are available.
- Fork and Dependabot PRs still run the build and test checks, but skip SonarCloud analysis and Cloudflare preview deployment because GitHub does not provide repository secrets to those runs. The workflows report these skips in the job summary.
- Backend PR checks build the API and run deployment guardrail checks; migrations and Render deployment run only after a push to `dev`, `staging`, or `main` (or a manual dispatch).
- Trusted frontend PRs publish a Cloudflare Pages branch preview. Pushes to `dev`, `staging`, and `main` deploy to their matching environments.
- The branch names in the workflows select the environment explicitly. Changing GitHub's default branch does not change these CI/CD targets.

### 5. Commit & PR Standards (Conventional Commits)
All commit messages and PR titles must follow **Conventional Commits** using **Imperative Tense** for the entire message (header and body). PR titles are strictly enforced by [`.github/workflows/lint-pr.yml`](.github/workflows/lint-pr.yml):

| Type | Impact on SemVer | Purpose |
|---|---|---|
| `feat:` / `feat!:` | **MINOR** (or **MAJOR** with `!`) | New feature or capability |
| `fix:` / `fix!:` | **PATCH** (or **MAJOR** with `!`) | Bug fix or defect remediation |
| `perf:` | **PATCH** (or inherits target) | Performance optimization |
| `chore:`, `refactor:`, `test:`, `build:`, `ci:`, `docs:`, `style:` | Inherits base version (increments pre-release counter) | Internal plumbing, tests, tooling, or formatting |
| `BREAKING CHANGE:` | **MAJOR** | Placed in commit body to trigger major bump |

### 6. Branch Notes & Lifecycle Policy
- **Feature & Working Branches**: Work on prefixed branches (`feat/`, `fix/`, `chore/`, etc.) requires maintaining a running Branch Notes doc at `docs/branch-notes/[normalized-branch-name]-notes.md` with sections: Discoveries & Deviations, Blockers & Risks (4a), Quick Wins (4b), and Deferred Items (4c).
- **PRs**: Branch notes provide review context in the PR diff and history; they are not kept on long-lived branches.
- **`dev` Cleanup**: On every push to `dev`, [`.github/workflows/cleanup-branch-notes.yml`](.github/workflows/cleanup-branch-notes.yml) removes branch-note files from `docs/branch-notes/` and retains `.gitkeep`. This keeps notes out of release promotions and avoids cleanup bot commits on `staging` or `main`. The separate `main`-to-`dev` history sync after a promotion is a maintainer PR, not a CI automation.
- **Promotion Guard**: [`.github/workflows/guard-branch-notes.yml`](.github/workflows/guard-branch-notes.yml) fails any PR into `staging` or `main` whose merge result still contains branch notes (for example a hotfix that kept its notes, or a promotion opened before the `dev` cleanup finished). Remove the files and push again; the PR keeps them for reference.
- **Local Exclusions (Contribution Mode)**: External contributors may configure `/docs/branch-notes/` in `.git/info/exclude` to keep transient notes local without committing them upstream.

## ⚖️ License and CLA

Please note that this project is **Source-Available and Proprietary**. By submitting a Pull Request, you agree to grant the project owner a perpetual, worldwide, non-exclusive, no-charge, royalty-free, irrevocable copyright license to reproduce, prepare derivative works of, publicly display, publicly perform, sublicense, and distribute your contributions.


