# Capsule 2.0.0 release

The `Windows x64 release` workflow runs only for the `2.0.0` tag. The tag must remain unused until the pull request has passed its Windows build and smoke-test workflow and has been merged into `main`.

The release job performs, in order:

1. Restore the .NET 10 solution.
2. Build the Release configuration on `windows-latest`.
3. Run the smoke-test executable.
4. Publish a self-contained, single-file `win-x64` application.
5. Zip the published application as `Capsule-2.0.0-win-x64.zip`.
6. Create the GitHub Release and attach that ZIP.

The release action is the final workflow step, so a failed build, test or publish cannot create a release. The normal build workflow also uploads a short-lived Windows x64 artifact for pull-request review.
