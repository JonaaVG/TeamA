#!/bin/sh
# The browser runs as a nonroot user in the isolated test container.
exec /usr/bin/chromium --no-sandbox "$@"
