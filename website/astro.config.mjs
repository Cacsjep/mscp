// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';

// MS Community Plugins docs on GitHub Pages at https://xmscp.com/ (custom domain; public/CNAME keeps it on every deploy;
// the old https://cacsjep.github.io/mscp/ addresses forward to it). The gh-pages branch is written by
// .github/workflows/docs.yml. Until 2026-12 the site was built with MkDocs; every page kept its address.
const site = 'https://xmscp.com';
const base = '/';
const description =
	'Free open-source Milestone XProtect plugins, Smart Client extensions, device drivers, and VMS tools - community-built add-ons for video surveillance and security management';

export default defineConfig({
	site,
	base,
	trailingSlash: 'ignore',
	// The changelog and third-party notices pages read CHANGELOG.md and THIRD-PARTY-NOTICES.txt of the repository root.
	vite: { server: { fs: { allow: ['..'] } } },
	integrations: [
		starlight({
			// No Previous / Next cards under the pages.
			pagination: false,
			title: 'MS Community Plugins',
			description,
			logo: { src: './src/assets/logo.svg', alt: '' },
			// Inter (as on blickholm.com), the community look (src/community, copied from ax-library's design folder), then MSCP's own.
			customCss: ['@fontsource-variable/inter', './src/community/community.css', './src/styles/mscp.css'],
			social: [
				{ icon: 'github', label: 'GitHub', href: 'https://github.com/Cacsjep/mscp' },
				{ icon: 'linkedin', label: 'LinkedIn', href: 'https://www.linkedin.com/in/christoph-acs-70150795/' },
				{ icon: 'youtube', label: 'YouTube', href: 'https://www.youtube.com/@blickholm' },
			],
			editLink: { baseUrl: 'https://github.com/Cacsjep/mscp/edit/main/website/' },
			lastUpdated: false,
			components: {
				// Light and dark: Starlight's ThemeProvider sets the stored choice before the first paint; the header's
				// switch (src/community/Header.astro) replaces Starlight's theme select.
				ThemeSelect: './src/components/NoThemeSelect.astro',
				Header: './src/community/Header.astro',
				Hero: './src/community/Hero.astro',
				PageFrame: './src/community/PageFrame.astro',
				Footer: './src/community/Footer.astro',
			},
			head: [
				// The card a shared link shows (LinkedIn, X, WhatsApp, Slack, Teams, Discord): public/og/mscp.png, 1200 x 630,
				// absolute URL. Starlight writes og:title, og:description and og:url per page.
				{ tag: 'meta', attrs: { property: 'og:image', content: `${site}/og/mscp.png` } },
				{ tag: 'meta', attrs: { property: 'og:image:type', content: 'image/png' } },
				{ tag: 'meta', attrs: { property: 'og:image:width', content: '1200' } },
				{ tag: 'meta', attrs: { property: 'og:image:height', content: '630' } },
				{ tag: 'meta', attrs: { property: 'og:image:alt', content: 'MS Community Plugins: free open-source plugins for Milestone XProtect' } },
				{ tag: 'meta', attrs: { name: 'twitter:card', content: 'summary_large_image' } },
				{ tag: 'meta', attrs: { name: 'twitter:image', content: `${site}/og/mscp.png` } },
				{ tag: 'meta', attrs: { name: 'twitter:image:alt', content: 'MS Community Plugins: free open-source plugins for Milestone XProtect' } },
				{
					tag: 'script',
					attrs: { type: 'application/ld+json' },
					content: JSON.stringify({
						'@context': 'https://schema.org',
						'@type': 'SoftwareApplication',
						name: 'MS Community Plugins',
						description,
						url: `${site}${base}/`,
						applicationCategory: 'SecurityApplication',
						operatingSystem: 'Windows',
						offers: { '@type': 'Offer', price: '0', priceCurrency: 'USD' },
						sourceOrganization: { '@type': 'Organization', name: 'MS Community Plugins', url: 'https://github.com/Cacsjep/mscp' },
					}),
				},
			],
			// The navigation of the MkDocs site, in the same order.
			sidebar: [
				{ label: 'Home', link: '/' },
				{ label: 'Docs overview', slug: 'docs' },
				{ label: 'Download', slug: 'getting-started/installation' },
				{ label: 'Silent Install', slug: 'getting-started/silent-install' },
				{
					label: 'Plugins',
					items: [
						{ label: 'All plugins', slug: 'plugins' },
						{
							label: 'Admin Plugins',
							collapsed: true,
							items: [
								{ label: 'Auditor', slug: 'plugins/admin/auditor' },
								{ label: 'Barcode Reader', slug: 'plugins/admin/barcode-reader' },
								{ label: 'Certificate Watchdog', slug: 'plugins/admin/cert-watchdog' },
								{ label: 'Colored Timeline', slug: 'plugins/admin/colored-timeline' },
								{ label: 'HTTP Requests', slug: 'plugins/admin/http-requests' },
								{ label: 'Metadata Viewer', slug: 'plugins/admin/metadata-viewer' },
								{ label: 'PKI', slug: 'plugins/admin/pki' },
								{ label: 'RTMP Streamer', slug: 'plugins/admin/rtmp-streamer' },
								{ label: 'Server Log Viewer', slug: 'plugins/admin/server-log-viewer' },
							],
						},
						{
							label: 'Smart Client',
							collapsed: true,
							items: [
								{ label: 'Flex Viewer', slug: 'plugins/smart-client/flexview' },
								{ label: 'Live Exporter', slug: 'plugins/smart-client/live-exporter' },
								{ label: 'Metadata Display', slug: 'plugins/smart-client/metadata-display' },
								{ label: 'Monitor RTMP Streamer', slug: 'plugins/smart-client/monitor-rtmp-streamer' },
								{ label: 'Notepad', slug: 'plugins/smart-client/notepad' },
								{ label: 'Remote Control', slug: 'plugins/smart-client/sc-remote-control' },
								{ label: 'Remote Manager', slug: 'plugins/smart-client/remote-manager' },
								{ label: 'RTSP Streamer', slug: 'plugins/smart-client/rtsp-streamer' },
								{ label: 'Smart Bar', slug: 'plugins/smart-client/smartbar' },
								{ label: 'Snapshot Report', slug: 'plugins/smart-client/snapreport' },
								{ label: 'System Status', slug: 'plugins/smart-client/system-status' },
								{ label: 'Timelapse', slug: 'plugins/smart-client/timelapse' },
								{ label: 'Timeline Jump', slug: 'plugins/smart-client/timeline-jump' },
								{ label: 'Todo List', slug: 'plugins/smart-client/todo-list' },
								{ label: 'View Carousel', slug: 'plugins/smart-client/view-carousel' },
								{ label: 'Weather', slug: 'plugins/smart-client/weather' },
								{ label: 'Web Viewer', slug: 'plugins/smart-client/web-viewer' },
							],
						},
					],
				},
				{
					label: 'Device Drivers',
					collapsed: true,
					items: [
						{ label: 'RTMP Push Driver', slug: 'plugins/device-drivers/rtmp' },
						{ label: 'RTSP Driver', slug: 'plugins/device-drivers/rtsp' },
					],
				},
				{
					label: 'Standalone Applications',
					collapsed: true,
					items: [{ label: 'Auto Exporter', slug: 'standalone-applications/auto-exporter' }],
				},
				{ label: 'Local Download Page', slug: 'getting-started/local-download-page' },
				{ label: 'Support', slug: 'support/reporting-bugs' },
				{ label: 'Security & Trust', slug: 'support/security' },
				{ label: 'Changelog', slug: 'support/changelog' },
				{ label: 'Third-Party Notices', slug: 'support/third-party-notices' },
			],
		}),
	],
});
