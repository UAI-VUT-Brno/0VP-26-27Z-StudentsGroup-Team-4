#!/usr/bin/env bash
# Copies skills/<name>/ to .claude/skills/<name>/ so Claude Code discovers the skill,
# registers the skill's subagents (skills/<name>/agents/*.md) under .claude/agents/,
# and copies skills/<name>/ to .github/skills/<name>/ so GitHub Copilot's Agent Skills
# runtime (VS Code, Copilot CLI, the Copilot app) discovers the same skill as /<name>.
# The source of truth stays in skills/ - never edit any of the generated copies by
# hand. See SOUL.md §5: both copies are the same files, just at the root each tool's
# Agent Skills implementation expects (open standard, agentskills.io).
#
#   bash scripts/sync-claude-skills.sh              # sync issue-to-pr
#   bash scripts/sync-claude-skills.sh --check      # change nothing, exit 1 if out of sync
#   bash scripts/sync-claude-skills.sh other-skill  # sync another skill
set -euo pipefail

SKILL="issue-to-pr"
CHECK=0
for arg in "$@"; do
  case "$arg" in
    --check) CHECK=1 ;;
    *) SKILL="$arg" ;;
  esac
done

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SOURCE="$REPO_ROOT/skills/$SKILL"
CLAUDE_TARGET="$REPO_ROOT/.claude/skills/$SKILL"
COPILOT_TARGET="$REPO_ROOT/.github/skills/$SKILL"
AGENTS_SOURCE="$SOURCE/agents"
AGENTS_TARGET="$REPO_ROOT/.claude/agents"

if [[ ! -d "$SOURCE" ]]; then
  echo "Source skill not found: $SOURCE" >&2
  exit 1
fi

if (( CHECK )); then
  status=0

  # 1) The whole skill directory must match each generated copy.
  for target in "$CLAUDE_TARGET" "$COPILOT_TARGET"; do
    if ! diff -r "$SOURCE" "$target" > /dev/null 2>&1; then
      echo "Out of sync: $target" >&2
      status=1
    fi
  done

  # 2) Every subagent must be registered under .claude/agents/ with identical content.
  if [[ -d "$AGENTS_SOURCE" ]]; then
    for file in "$AGENTS_SOURCE"/*.md; do
      [[ -e "$file" ]] || continue
      name="$(basename "$file")"
      if ! cmp -s "$file" "$AGENTS_TARGET/$name"; then
        echo "Out of sync: $AGENTS_TARGET/$name" >&2
        status=1
      fi
    done
  fi

  if (( status == 0 )); then
    echo "In sync: $CLAUDE_TARGET, $COPILOT_TARGET and $AGENTS_TARGET"
    exit 0
  fi
  echo "Run: bash scripts/sync-claude-skills.sh $SKILL" >&2
  exit 1
fi

# Skill copies: recreated from scratch so files deleted in skills/ disappear too.
for target in "$CLAUDE_TARGET" "$COPILOT_TARGET"; do
  rm -rf "$target"
  mkdir -p "$target"
  cp -R "$SOURCE/." "$target/"
  echo "Synced $SOURCE -> $target"
done

# Subagent registration: .claude/agents/ is shared, so only the files that exist in
# skills/<name>/agents/ are copied (other agents in that directory are left alone).
# GitHub Copilot's Agent Skills standard has no separate subagent concept; the
# orchestrator SKILL.md itself tells the agent to read agents/*.md from the skill
# directory it just loaded, so no extra copy is needed for Copilot here.
if [[ -d "$AGENTS_SOURCE" ]]; then
  mkdir -p "$AGENTS_TARGET"
  for file in "$AGENTS_SOURCE"/*.md; do
    [[ -e "$file" ]] || continue
    cp "$file" "$AGENTS_TARGET/"
    echo "Registered agent: $AGENTS_TARGET/$(basename "$file")"
  done
fi
