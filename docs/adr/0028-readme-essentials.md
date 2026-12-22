---
id: 28
title: README essentials
status: accepted
date: 2026-12-08
deciders:
- Philippe Matray
tags:
- subject:docs
---

# README essentials

## Context and Problem Statement

A visitor judges a repository by its README. readme-forge scored eleven essentials and enforced them through its harmonize runs; once it is archived, nothing would.

## Decision Outcome

Every README carries the eleven essentials: banner or logo, badges, table of contents, features, tech stack, install, usage or getting started, code blocks, roadmap, contributing and license.

The decision applies to every repository but those readme-forge left out of its README check (`exclude_names` of its `portfolio.config.json`, and its default `exclude_suffixes: -backup`). Its names applied under every owner, so the scope excepts them as `*/<name>`. The scope also leaves out a repository created less than 30 days ago (`min-age`) and one topped `forge-ignore` (`except-topic`).

```virgil
scope:
  min-age: 30
  except-topic: forge-ignore
  except:
    - "*/.github"
    - "*/*-backup"
    - "*/AAA"
    - "*/LegacyModernization"
    - "*/FormidableAnalyse"
    - "*/fire-book"
    - "*/master60"
    - "*/ids-microservices"
    - "*/StateOfTheArtAI"
    - "*/ids-llm"
    - "*/Platformer2D_Brackeys"
    - "*/G3.TreasuresMonsters.Java"
    - "*/gbstudio-solstice"
    - "*/phmatray"
    - "*/Nexum"
    - "*/EmptyRepo"
    - "*/NetLibTemplate"
    - "*/cap-support"
    - "*/YendorSupport"
    - "*/nugetkeep-releases"
    - "*/ninjadog-product"
    - "*/openjam-monorepo"
    - "*/aspie-consult"
    - "*/garry-brain"
checks:
  - builtin: readme-essentials
```

## Consequences

- Ported from readme-forge `detect()`; the 21-feature richness score is not.
- A repository listed in `Virgil:Exclude` is never judged.
- Repositories excepted by the scope are out of scope for this decision only: every other decision still judges them.
