// Checks that this folder is the copy of the community look that design/sync.mjs in ax-library made
// (the hashes in design.lock.json). Run by the site's build: a file edited by hand stops the build.
// To change the look, change ax-library's design folder and sync again.
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const lock = JSON.parse(readFileSync(join(here, 'design.lock.json'), 'utf8'));
const bad = [];
for (const [name, hash] of Object.entries(lock.files)) {
	let text = '';
	try {
		text = readFileSync(join(here, name), 'utf8').replace(/\r\n/g, '\n');
	} catch {}
	if (createHash('sha256').update(text).digest('hex') !== hash) bad.push(name);
}
if (bad.length) {
	console.error(`The community look in ${here} was edited by hand: ${bad.join(', ')}.\nChange ax-library's design folder and run its design/sync.mjs again.`);
	process.exit(1);
}
console.log(`community look: copy of design ${lock.commit}, unchanged`);
