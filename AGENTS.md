# Ember development rules

- Keep assignments focused. Read the relevant code, history, and logs before editing. Preserve existing customizations and unrelated working changes. Keep refactors and dependency upgrades in separate assignments.
- Keep production binaries, libraries, databases, settings, and caches untouched during development. Use isolated profiles, database copies, and disposable media fixtures. Deploy, commit, tag, or push only when explicitly requested.
- Test in proportion to the change. Reproduce a reported defect where practical, exercise the affected path, and verify the appropriate x86 build when required. Distinguish fixture results, live tests, user-reported observations, and hypotheses.
- After every completed application build, prepare and verify a complete, deployable Release x86 output in `EmberMM - Release - x86`. Confirm that the standard folder contains the tested binaries in the expected layout before handing off the build.
- Use source and Git first. Use REA when compiled evidence adds value, such as establishing binary provenance or verifying a dependency or CIL difference. Skip it for ordinary source tracing.
- Keep tool output focused. Filter large logs and diffs to relevant evidence, capture counts and exact errors, and omit credentials, private media paths when unnecessary, and raw artifact dumps.
- Preserve recovery checkpoints. Before tagging an accepted build, review the complete diff, run `git diff --check`, and verify the portable copy against the accepted deployment. Keep profile data outside preserved builds. Record scope, validation, and remaining issues in the changelog.
