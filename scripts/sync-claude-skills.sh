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

# Prints every file in .claude/agents/ that has no source in any skills/*/agents/
# (i.e. the agent was deleted or renamed in skills/ and its registered copy was left behind).
find_orphaned_agents() {
  [[ -d "$AGENTS_TARGET" ]] || return 0
  local file name
  for file in "$AGENTS_TARGET"/*.md; do
    [[ -e "$file" ]] || continue
    name="$(basename "$file")"
    if ! compgen -G "$REPO_ROOT/skills/*/agents/$name" > /dev/null; then
      echo "$file"
    fi
  done
}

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

  # 3) No orphaned agent may remain in .claude/agents/ (deleted from skills/<name>/agents/).
  while IFS= read -r orphan; do
    echo "Orphaned agent (no source in skills/*/agents/): $orphan" >&2
    status=1
  done < <(find_orphaned_agents)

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

# Orphaned agents: registered copies whose source was deleted from skills/*/agents/.
while IFS= read -r orphan; do
  rm -f "$orphan"
  echo "Removed orphaned agent: $orphan"
done < <(find_orphaned_agents)

# Subagent registration: .claude/agents/ is shared by both Claude Code and VS Code
# GitHub Copilot, so only the files that exist in skills/<name>/agents/ are copied
# here (agents of other skills are left alone, and no separate
# .github/agents/ copy is created).
if [[ -d "$AGENTS_SOURCE" ]]; then
  mkdir -p "$AGENTS_TARGET"
  for file in "$AGENTS_SOURCE"/*.md; do
    [[ -e "$file" ]] || continue
    cp "$file" "$AGENTS_TARGET/"
    echo "Registered agent: $AGENTS_TARGET/$(basename "$file")"
  done
fi
