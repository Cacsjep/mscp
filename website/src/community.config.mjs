// What the community look (src/community, a copy from ax-library's design folder) shows on the MSCP docs: the
// sections of the bottom tab bar, the note in the bottom-left corner and the footer line. Imprint and privacy are
// Blickholm's; this site keeps no text of its own for them.
export default {
	tabs: [
		{ label: 'Home', href: '/', match: ['/'] },
		{ label: 'Catalog', href: '/plugins/', match: ['/plugins/', '/standalone-applications/'] },
		{ label: 'Download', href: '/getting-started/installation/', match: ['/getting-started/'] },
		{ label: 'Support', href: '/support/reporting-bugs/', match: ['/support/'] },
	],
	note: 'Not affiliated with or supported by Milestone Systems · XProtect™ is a trademark of Milestone Systems A/S',
	footer:
		'An open-source project powered by <a href="https://blickholm.com">Blickholm GmbH</a> · <a href="https://blickholm.com/imprint">Imprint</a> · <a href="https://blickholm.com/privacy">Privacy</a>',
};
