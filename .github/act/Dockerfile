# The act image plus ICU. GitHub's runners have it, dotnet aborts without it, and running in
# invariant mode instead fails the 21 tests that use fr-FR.
FROM catthehacker/ubuntu:act-latest
RUN apt-get update && apt-get install -y --no-install-recommends libicu-dev && rm -rf /var/lib/apt/lists/*
