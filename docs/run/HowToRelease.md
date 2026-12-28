
Current we are using  MinVer https://github.com/adamralph/minver for versioning which is based on git tags.

If you tag the version is "as is" for example `9.1.3` the next version is base off the last tag + alpha + the height of the commit `9.1.4-alpha.0.1`

A tag also triggers the "Release" workflow (`release.yml`), which builds the packages and pushes them to nuget once the core tests pass and a reviewer approves it. See [ADR 0098](../adr/0098-publish-to-nuget-with-trusted-publishing.md).

When you create a release in GitHub is also tags the code so we generally use that to trigger a release.


- Click on "Releases" https://github.com/BrighterCommand/Brighter/releases
- Edit the current draft release notes and copy the release notes to use in the new release
- Delete the draft release
- Click "Draft a new release"
- Click "Choose a tag"
- Create a new tag `9.1.3`
- Make sure the "Target" is master
- Add "Release Title" `9.1.3`
- Paste release notes from the Draft
- Don't click "This is a pre-release"
- Click "Create a discussion for this release"
- Click "Publish release"
- The "Release" workflow waits for the core tests, which run in the `build` job of the "CI" workflow. If that job fails, nothing is published. Re-run it, then re-run "Release".
- Check the broker and database tests in the "CI" workflow for the tag. The live AWS, Azure and Google Cloud jobs do not run on tags, so check those in the latest "CI" run on master. The "Release" workflow does not wait for any of these tests.
- Approve the "Release" workflow for the `nuget` environment, and check that it goes green.
- Check nuget https://www.nuget.org/profiles/BrighterCommand to see if the packages are there can take a while.
- If all has worked, delete the current draft release, a new one will be created on the next pull request


If you are thinking why don't we just convert the pre-release draft to a proper release? Yes that would be nice, but due to a bug in github github actions do not trigger when you do that  ¯\_(ツ)_/¯. 
