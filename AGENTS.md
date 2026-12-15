# Notes for coding agents

## How this project is published

Development happens in a separate repository. The public repository gets one commit per released
version and nothing else.

If there's a `private/` folder at the top of the repository, you're in the development repository.
Read `private/README.md` before you change anything. It says what may and may not reach the public
repository. When you're asked to cut a release, follow `private/RELEASING.md`.

If there's no `private/` folder, you're in the public repository. Don't commit or push here. A commit on
its `main` stops the next release until someone removes it. To suggest a change, open an issue or a pull
request. It won't be merged here, but it can be copied into the development repository and ship with the
next release.

## This project

<!-- Notes about this project for coding agents go here: how to run the tests, code rules, layout.
CLAUDE.md and GEMINI.md import this file, so this is the one place to write them. -->
