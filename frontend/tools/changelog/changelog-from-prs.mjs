// A release's changelog section from the merged pull requests (task 2.15): every PR merged into main up to now, grouped
// by its Conventional Commit type — features, fixes, infrastructure, docs — newest last, each with its link.
// Run in frontend/ (needs the GitHub CLI, signed in): `node tools/changelog/changelog-from-prs.mjs [--since <PR number>]`
// prints Markdown to paste under the version heading of CHANGELOG.md; `--since 66` lists only PRs after #66.
import { execFileSync } from 'node:child_process';

const since = Number(process.argv[process.argv.indexOf('--since') + 1] || 0) || 0;
const repository = execFileSync('gh', ['repo', 'view', '--json', 'nameWithOwner', '-q', '.nameWithOwner'], {
  encoding: 'utf8',
}).trim();
const pulls = JSON.parse(
  execFileSync(
    'gh',
    ['pr', 'list', '--state', 'merged', '--base', 'main', '--limit', '500', '--json', 'number,title'],
    { encoding: 'utf8' },
  ),
)
  .filter((pull) => pull.number > since)
  .sort((a, b) => a.number - b.number);

const groups = { Features: [], Fixes: [], Infrastructure: [], Docs: [] };
const group = (title) => {
  const [, type = '', scope = ''] = /^(\w+)(?:\(([^)]*)\))?!?:/.exec(title) ?? [];
  if (type === 'docs') return 'Docs';
  if (type === 'fix') return 'Fixes';
  if ((type === 'feat' || type === 'perf') && !['deploy', 'ci'].includes(scope)) return 'Features';
  return 'Infrastructure'; // ci, chore, test, refactor, build, deployment
};
for (const pull of pulls) {
  const scope = /^\w+\(([^)]*)\)/.exec(pull.title)?.[1];
  const text = pull.title.replace(/^\w+(\([^)]*\))?!?:\s*/, '');
  const link = `[#${pull.number}](https://github.com/${repository}/pull/${pull.number})`;
  groups[group(pull.title)].push(
    `- ${scope ? `**${scope}:** ${text}` : text[0].toUpperCase() + text.slice(1)} (${link})`,
  );
}
for (const [name, lines] of Object.entries(groups)) {
  if (lines.length) console.log(`### ${name}\n\n${lines.join('\n')}\n`);
}
