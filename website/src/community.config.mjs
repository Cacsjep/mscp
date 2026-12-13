// What the community look (src/community, a copy from ax-library's design folder) shows on the MSCP site: the main
// links of the header, Download and GitHub, the start page (its numbers, sections and closing band), the footer's
// columns and the trademark line. Paths are inside the site (its base is added); imprint and privacy are Blickholm's.
export default {
	name: 'MS Community Plugins',
	repo: 'Cacsjep/mscp',
	links: [
		{ label: 'Plugins', href: '/plugins/', match: ['/plugins/', '/standalone-applications/'] },
		{ label: 'Download', href: '/getting-started/installation/', match: ['/getting-started/'] },
		{ label: 'Changelog', href: '/support/changelog/', match: ['/support/changelog/'] },
		{ label: 'Support', href: '/support/reporting-bugs/', match: ['/support/reporting-bugs/', '/support/security/', '/support/third-party-notices/'] },
	],
	download: '/getting-started/installation/',
	github: 'https://github.com/Cacsjep/mscp',
	youtube: 'https://www.youtube.com/@blickholm',
	issues: 'https://github.com/Cacsjep/mscp/issues',
	// Enterprise Support: the MSCP SLA on blickholm.com.
	enterprise: 'https://blickholm.com/products/mscp-sla',
	license: 'MIT',
	// The security scan the start page dates: the last successful run of GitHub's CodeQL default setup on main.
	scan: 'dynamic/github-code-scanning/codeql',
	// The dependency check the start page dates: the last successful run of this workflow on main.
	deps: '.github/workflows/dependencies.yml',
	about: 'A free, open-source collection of plugins and device drivers for Milestone XProtect™, made with the support of Blickholm GmbH.',
	// The numbers the start page shows until the browser has read GitHub's (GitHub API, 2026-12-12).
	stats: { total: 5510, version: '3.8.1', stars: 18 },
	requirements: 'Milestone XProtect 2023 R3 or newer · Smart Client plugins 2024 R1',
	note: 'Not affiliated with or supported by Milestone Systems · XProtect™ is a trademark of Milestone Systems A/S',
	// The start page: sections in this order, the entries of each in natural order.
	sections: [
		{
			name: 'Smart Client plugins',
			icon: 'monitor',
			text: 'For operators: views, tools and workspaces inside the XProtect Smart Client.',
			items: [
				{ name: 'Flex View', href: '/plugins/smart-client/flexview/', text: 'Design custom view layouts beyond the standard view templates.' },
				{ name: 'Live Exporter', href: '/plugins/smart-client/live-exporter/', text: 'Toolbar flyout window that mirrors the most recently clicked camera in independent playback and marks a (start, end) range for the export list.' },
				{ name: 'Metadata Display', href: '/plugins/smart-client/metadata-display/', text: 'Render any value from a metadata channel as a dashboard widget: lamp, number, gauge, or text.' },
				{ name: 'Monitor RTMP Streamer', href: '/plugins/smart-client/monitor-rtmp-streamer/', text: 'Capture desktop monitors and stream via RTMP.' },
				{ name: 'Notepad', href: '/plugins/smart-client/notepad/', text: 'Simple text editor for operator notes.' },
				{ name: 'Remote Manager', href: '/plugins/smart-client/remote-manager/', text: 'Unified tree-based manager for hardware web interfaces, custom websites, and RDP connections with drag-and-drop organization.' },
				{ name: 'Remote Control', href: '/plugins/smart-client/sc-remote-control/', text: 'Control Smart Client remotely via REST API with Swagger UI.' },
				{ name: 'Smart Bar', href: '/plugins/smart-client/smartbar/', text: 'A hotkey-opened command palette for quickly finding and launching cameras, views, commands, and programs with keyboard control, recent items, and undo history.' },
				{ name: 'Snapshot Report', href: '/plugins/smart-client/snapreport/', text: 'Camera snapshot PDF report generator.' },
				{ name: 'System Status', href: '/plugins/smart-client/system-status/', text: 'Toolbar button and flyout showing online versus total enabled cameras and the connected users with their client type.' },
				{ name: 'Timelapse', href: '/plugins/smart-client/timelapse/', text: 'Generate timelapse videos from recorded cameras with multi-camera stitch support.' },
				{ name: 'Timeline Jump', href: '/plugins/smart-client/timeline-jump/', text: 'Toolbar flyout to jump the playback timeline backward or forward by configurable increments (seconds, minutes, hours, days).' },
				{ name: 'Todo List', href: '/plugins/smart-client/todo-list/', text: 'Operator checklist view item with free-form tasks or pre-defined shift templates.' },
				{ name: 'View Carousel', href: '/plugins/smart-client/view-carousel/', text: 'Cycle through Smart Client views inside a single view item slot.' },
				{ name: 'Weather', href: '/plugins/smart-client/weather/', text: 'Live weather display powered by Open-Meteo.' },
				{ name: 'Web Viewer', href: '/plugins/smart-client/web-viewer/', text: 'Embed any web page (dashboard, status board, intranet site) in a view item with optional credentials and self-signed cert tolerance.' },
			],
		},
		{
			name: 'Admin plugins',
			icon: 'shield',
			text: 'For administrators: auditing, certificates, logs, streaming and automation in the Management Client and Event Server.',
			items: [
				{ name: 'Auditor', href: '/plugins/admin/auditor/', text: 'Audit user access to recorded video with per-user rules.' },
				{ name: 'Barcode Reader', href: '/plugins/admin/barcode-reader/', text: 'Decode QR and 1D/2D barcodes from live cameras; bookmarks and rule events.' },
				{ name: 'Certificate Watchdog', href: '/plugins/admin/cert-watchdog/', text: 'Monitor SSL certificate expiry for all HTTPS endpoints.' },
				{ name: 'Colored Timeline', href: '/plugins/admin/colored-timeline/', text: 'Render any pair of camera events (edge motion, line crossings, access control) as colored ribbons or per-event markers on the Smart Client playback timeline.' },
				{ name: 'HTTP Requests', href: '/plugins/admin/http-requests/', text: 'HTTP request actions that are more powerful and flexible.' },
				{ name: 'Metadata Viewer', href: '/plugins/admin/metadata-viewer/', text: 'Subscribe to a metadata channel in the Management Client and inspect the live ONVIF event stream with a syntax-highlighted XML preview.' },
				{ name: 'PKI', href: '/plugins/admin/pki/', text: 'Internal certificate authority and TLS vault: issue Root/Intermediate CAs, generate HTTPS/802.1X/Service certs, deploy with the bundled Cert Installer.' },
				{ name: 'RTMP Streamer', href: '/plugins/admin/rtmp-streamer/', text: 'Stream cameras to RTMP destinations (YouTube, Twitch, Facebook).' },
				{ name: 'Server Log Viewer', href: '/plugins/admin/server-log-viewer/', text: 'Browse the 2026 R1+ System, Audit and Rule logs with time ranges, filter lists and search instead of LogsQL.' },
			],
		},
		{
			name: 'Device drivers',
			icon: 'video',
			text: 'For the Recording Server: bring RTMP and RTSP sources into XProtect.',
			items: [
				{ name: 'RTMP Push Driver', href: '/plugins/device-drivers/rtmp/', text: 'Receive RTMP/RTMPS push streams (H.264) directly into XProtect™.' },
				{ name: 'RTSP Driver', href: '/plugins/device-drivers/rtsp/', text: 'Pull RTSP streams (H.264/H.265 + audio) from IP cameras with dual streams, rich status frames, and diagnostics.' },
			],
		},
		{
			name: 'Standalone applications',
			icon: 'app',
			text: 'Separate apps with their own installer, managed from the Management Client.',
			items: [
				{ name: 'Auto Exporter', href: '/standalone-applications/auto-exporter/', text: 'Scheduled and rule-triggered video exports (AVI, XProtect database, or timelapse MP4), with per-agent size and age limits, managed from the Management Client.' },
			],
		},
		{
			name: 'Services by Blickholm',
			icon: 'network',
			text: 'Paid services of Blickholm GmbH, who supports MSCP. The plugins stay free.',
			items: [
				{ name: 'xpremote', href: 'https://blickholm.com/products/xpremote', text: 'Gives your XProtect Mobile Server a name such as yourcompany.xpremote.com with a Let’s Encrypt certificate that renews itself.' },
			],
		},
	],
	columns: [
		{
			title: 'Project',
			links: [
				{ label: 'Plugins', href: '/plugins/' },
				{ label: 'Download', href: '/getting-started/installation/' },
				{ label: 'Changelog', href: '/support/changelog/' },
				{ label: 'Source on GitHub', href: 'https://github.com/Cacsjep/mscp' },
			],
		},
		{
			title: 'Support',
			links: [
				{ label: 'Report a bug', href: 'https://github.com/Cacsjep/mscp/issues/new?template=bug_report.md' },
				{ label: 'Request a feature', href: 'https://github.com/Cacsjep/mscp/issues/new?template=feature_request.md' },
				{ label: 'Community Support', href: 'https://github.com/Cacsjep/mscp/issues' },
				{ label: 'Enterprise Support', href: 'https://blickholm.com/products/mscp-sla' },
			],
		},
		{
			title: 'Trust',
			links: [
				{ label: 'Security & Trust', href: '/support/security/' },
				{ label: 'Third-party notices', href: '/support/third-party-notices/' },
				{ label: 'MIT License', href: 'https://github.com/Cacsjep/mscp/blob/main/LICENSE' },
			],
		},
		{
			title: 'Community',
			links: [
				{ label: 'GitHub', href: 'https://github.com/Cacsjep/mscp' },
				{ label: 'YouTube', href: 'https://www.youtube.com/@blickholm' },
				{ label: 'Community Support', href: 'https://github.com/Cacsjep/mscp/issues' },
				{ label: 'Enterprise Support', href: 'https://blickholm.com/products/mscp-sla' },
			],
		},
	],
};
