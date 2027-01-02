# Changelog

## [0.16.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.15.0...extension-v0.16.0) (2027-01-02)


### Features

* **daemon:** the Windows TEMP cleanup counts the entries that a program still uses ([#356](https://github.com/oleksandrdubyna88/wsl_care/issues/356)) ([cc956a7](https://github.com/oleksandrdubyna88/wsl_care/commit/cc956a792bcec5413964a124725cf766908e41b6)), closes [#355](https://github.com/oleksandrdubyna88/wsl_care/issues/355)
* **extension:** a page that cleans the Windows temp folder: look first, daily task, last run ([#364](https://github.com/oleksandrdubyna88/wsl_care/issues/364)) ([5c0e121](https://github.com/oleksandrdubyna88/wsl_care/commit/5c0e121c22bb7c037c15c8486c931ff62bfd7eda))
* **extension:** tell the person when a check becomes critical ([#357](https://github.com/oleksandrdubyna88/wsl_care/issues/357)) ([520d424](https://github.com/oleksandrdubyna88/wsl_care/commit/520d4242b9c16f65edcc96395107d09cf8a524b1)), closes [#221](https://github.com/oleksandrdubyna88/wsl_care/issues/221)
* **extension:** the Archive page shows the Windows archive too ([#359](https://github.com/oleksandrdubyna88/wsl_care/issues/359)) ([fa9ae45](https://github.com/oleksandrdubyna88/wsl_care/commit/fa9ae459ee6cf540226c237fd12a09807a77b350))
* **extension:** the Logs page shows what was cleaned on Windows too ([#363](https://github.com/oleksandrdubyna88/wsl_care/issues/363)) ([5f69078](https://github.com/oleksandrdubyna88/wsl_care/commit/5f690780706e64fb4753e72f8a61f9b9be309dce))


### Bug Fixes

* **extension:** a very long archive path never shows a folder name while full paths are off ([#360](https://github.com/oleksandrdubyna88/wsl_care/issues/360)) ([737b41e](https://github.com/oleksandrdubyna88/wsl_care/commit/737b41e4de01b79c05fabb438712e54100a9bdcc))
* **extension:** show the commit charge of Windows from its newest reading ([#362](https://github.com/oleksandrdubyna88/wsl_care/issues/362)) ([9787422](https://github.com/oleksandrdubyna88/wsl_care/commit/9787422b5b0af18bed173efb6ff567334befac3c)), closes [#358](https://github.com/oleksandrdubyna88/wsl_care/issues/358)
* **extension:** the Windows tasks can be installed for an Entra ID account ([#354](https://github.com/oleksandrdubyna88/wsl_care/issues/354)) ([933f3f0](https://github.com/oleksandrdubyna88/wsl_care/commit/933f3f0380d16641be265e3f10e9570b3eb1d147))

## [0.15.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.14.0...extension-v0.15.0) (2027-01-02)


### Features

* **daemon:** judge the large blocks the kernel can really use, and say when failed allocations keep coming back ([#340](https://github.com/oleksandrdubyna88/wsl_care/issues/340)) ([f90b44b](https://github.com/oleksandrdubyna88/wsl_care/commit/f90b44b48c369f9908ba61eb87192f3b025f1423))
* **daemon:** name more folders with repositories for the report of build output ([#342](https://github.com/oleksandrdubyna88/wsl_care/issues/342)) ([14d07e6](https://github.com/oleksandrdubyna88/wsl_care/commit/14d07e643130c944f324c9b7cc63d861f1b9ed95))
* **daemon:** the Windows program notices a full volume within minutes ([#343](https://github.com/oleksandrdubyna88/wsl_care/issues/343)) ([f2044f5](https://github.com/oleksandrdubyna88/wsl_care/commit/f2044f5949821bbbd44cf23019df5c6f71294a59))
* **extension:** clean old build folders with a button on the Settings page ([#345](https://github.com/oleksandrdubyna88/wsl_care/issues/345)) ([afc9346](https://github.com/oleksandrdubyna88/wsl_care/commit/afc93469d625eaf0a22f1f5adbd3b62714b2f937))
* **extension:** install and bundle daemon 0.14.0, and record its installation ([#351](https://github.com/oleksandrdubyna88/wsl_care/issues/351)) ([d2f200b](https://github.com/oleksandrdubyna88/wsl_care/commit/d2f200b06c354dfba6d68d640f111d06d4345c91))
* **extension:** the machines of the side panel are a list, and a choice moves nothing ([#346](https://github.com/oleksandrdubyna88/wsl_care/issues/346)) ([095f1bc](https://github.com/oleksandrdubyna88/wsl_care/commit/095f1bce9ee705c5b80b346082544674251d6f67))


### Bug Fixes

* **extension:** the Logs page shows no rows that wait for a later version ([#347](https://github.com/oleksandrdubyna88/wsl_care/issues/347)) ([492508c](https://github.com/oleksandrdubyna88/wsl_care/commit/492508c043dd92a23e219ce1aac4c92cbca9af6e))

## [0.14.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.13.0...extension-v0.14.0) (2027-01-02)


### Features

* **daemon:** compact the memory within five minutes of a failed kernel allocation ([#329](https://github.com/oleksandrdubyna88/wsl_care/issues/329)) ([8b4ccc6](https://github.com/oleksandrdubyna88/wsl_care/commit/8b4ccc68c45098eb16a1d76384ed7d7a64345525))
* **daemon:** judge disk health, disk errors and the display adapters ([#332](https://github.com/oleksandrdubyna88/wsl_care/issues/332)) ([f1aa7f6](https://github.com/oleksandrdubyna88/wsl_care/commit/f1aa7f66b3bb58759d5a16731a7a8e184694c0df))
* **daemon:** the daemon reports what wsl-care itself costs ([#335](https://github.com/oleksandrdubyna88/wsl_care/issues/335)) ([339a5b1](https://github.com/oleksandrdubyna88/wsl_care/commit/339a5b13781df15b5553fd8cda99086d95878f9a))
* **extension:** install and bundle daemon 0.13.0, and record its installation ([#338](https://github.com/oleksandrdubyna88/wsl_care/issues/338)) ([4d95011](https://github.com/oleksandrdubyna88/wsl_care/commit/4d95011f81ad78bff837248601e7b7bf38f96baf))

## [0.13.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.12.0...extension-v0.13.0) (2027-01-02)


### Features

* a help page in five languages, with pictures and a search by the text of an error ([#321](https://github.com/oleksandrdubyna88/wsl_care/issues/321)) ([971cce7](https://github.com/oleksandrdubyna88/wsl_care/commit/971cce76d6a94bbe242d42a8a1d753a7809fa67d))
* **daemon:** clean old bin and obj folders under ~/git (A24, off by default) ([#318](https://github.com/oleksandrdubyna88/wsl_care/issues/318)) ([66874a0](https://github.com/oleksandrdubyna88/wsl_care/commit/66874a03716f675a743c9a3b58eb9a7bf3278043))
* **extension:** install and bundle daemon 0.12.0, and record its installation ([#330](https://github.com/oleksandrdubyna88/wsl_care/issues/330)) ([7d08ab8](https://github.com/oleksandrdubyna88/wsl_care/commit/7d08ab8fb1affe34bf26585d37c2085174706242))


### Bug Fixes

* a copy of the log database to a NAS waits out a short refusal and never publishes an incomplete database ([#323](https://github.com/oleksandrdubyna88/wsl_care/issues/323)) ([5270085](https://github.com/oleksandrdubyna88/wsl_care/commit/5270085b697197dfddd675a75df2ab47c8314c39))
* **extension:** the history of another PC's machine starts at its first collection, and a server's settings name the file to change ([#325](https://github.com/oleksandrdubyna88/wsl_care/issues/325)) ([bb84981](https://github.com/oleksandrdubyna88/wsl_care/commit/bb849812832083388d7f65fade51d44b48e7a846))
* the side panel keeps its focus, its scroll position and its machine buttons in place ([#320](https://github.com/oleksandrdubyna88/wsl_care/issues/320)) ([f59884c](https://github.com/oleksandrdubyna88/wsl_care/commit/f59884c182550a15b74aa663034084d265a92dc0))

## [0.12.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.11.0...extension-v0.12.0) (2027-01-01)


### Features

* **extension:** install and bundle daemon 0.11.0, and record its installation ([#313](https://github.com/oleksandrdubyna88/wsl_care/issues/313)) ([d7e2504](https://github.com/oleksandrdubyna88/wsl_care/commit/d7e25043ee6fd87a63e9f6ba6213998658ebede6))
* **extension:** the Machines page installs on all machines at once, and accounts of one server share its daemon ([#306](https://github.com/oleksandrdubyna88/wsl_care/issues/306)) ([a8465bf](https://github.com/oleksandrdubyna88/wsl_care/commit/a8465bf5242a99db6d46333ba73b9602e8064d9f))
* the history of the Logs page also reads the log database ([#316](https://github.com/oleksandrdubyna88/wsl_care/issues/316)) ([124eed2](https://github.com/oleksandrdubyna88/wsl_care/commit/124eed256c71f2377a0d31b1d4878b8ca4a3cd94))
* the page Log database shows and controls the database and its shared folder ([#285](https://github.com/oleksandrdubyna88/wsl_care/issues/285)) ([#315](https://github.com/oleksandrdubyna88/wsl_care/issues/315)) ([4fe7441](https://github.com/oleksandrdubyna88/wsl_care/commit/4fe7441ee749ca925b50c4fb0f4be93da0437968))
* the run logs of every machine are collected into one database ([#285](https://github.com/oleksandrdubyna88/wsl_care/issues/285)) ([#312](https://github.com/oleksandrdubyna88/wsl_care/issues/312)) ([1b49e30](https://github.com/oleksandrdubyna88/wsl_care/commit/1b49e30b301c8b1e7724746bffd940b356c8a3c4))

## [0.11.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.10.0...extension-v0.11.0) (2027-01-01)


### Features

* **extension:** automatic updates on the Settings page, and why a server's timer leaves out a cleanup ([#295](https://github.com/oleksandrdubyna88/wsl_care/issues/295)) ([ae069f5](https://github.com/oleksandrdubyna88/wsl_care/commit/ae069f5f534b33d6ab8e2aba98050e3e820ce0e2))
* **extension:** install and bundle daemon 0.10.0 ([#301](https://github.com/oleksandrdubyna88/wsl_care/issues/301)) ([8dc0804](https://github.com/oleksandrdubyna88/wsl_care/commit/8dc0804aed8a61f5c6b8b55d2ce58c7a7da285f3))


### Bug Fixes

* **extension:** a second window no longer releases a live install of the Windows Time guard ([#297](https://github.com/oleksandrdubyna88/wsl_care/issues/297)) ([2b94de8](https://github.com/oleksandrdubyna88/wsl_care/commit/2b94de846c6c5b2b515bb63d45526d642b36f575))
* **extension:** the Logs page of a server shows Docker and what a cleanup would free there ([#300](https://github.com/oleksandrdubyna88/wsl_care/issues/300)) ([ff3f40a](https://github.com/oleksandrdubyna88/wsl_care/commit/ff3f40adcfd9725208b1fd003bd77f8d1079caea))
* the daily folder walk reads the worktrees once, and a cut walk is only a lower bound ([#296](https://github.com/oleksandrdubyna88/wsl_care/issues/296)) ([7794e55](https://github.com/oleksandrdubyna88/wsl_care/commit/7794e55f2bc76dbe3c07f7fbe344cf8702dd89ba))

## [0.10.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.9.1...extension-v0.10.0) (2026-12-31)


### Features

* **daemon:** the daemon installs its own newer releases ([#287](https://github.com/oleksandrdubyna88/wsl_care/issues/287)) ([edb2bd5](https://github.com/oleksandrdubyna88/wsl_care/commit/edb2bd5f3d5176c8828c57c177a2065085a379b8))
* **extension:** a Machines page that installs, updates and checks the daemon everywhere ([#291](https://github.com/oleksandrdubyna88/wsl_care/issues/291)) ([f31897e](https://github.com/oleksandrdubyna88/wsl_care/commit/f31897ef66ec6ac735100bbebfc20bcaa28ca9c2))
* **extension:** install and bundle daemon 0.9.0, and record its installation ([#292](https://github.com/oleksandrdubyna88/wsl_care/issues/292)) ([391d7e7](https://github.com/oleksandrdubyna88/wsl_care/commit/391d7e7efe2462bff100f7f363d311dcfa02d757))


### Bug Fixes

* **daemon:** a plain Linux server is not asked about Windows, and shows that it needs a restart ([#294](https://github.com/oleksandrdubyna88/wsl_care/issues/294)) ([eaca66f](https://github.com/oleksandrdubyna88/wsl_care/commit/eaca66f129994527a16994a2e22d058dd79d1727))

## [0.9.1](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.9.0...extension-v0.9.1) (2026-12-31)


### Bug Fixes

* **extension:** publish with vsce 4.1.1, whose token request names the API version ([#283](https://github.com/oleksandrdubyna88/wsl_care/issues/283)) ([5c58624](https://github.com/oleksandrdubyna88/wsl_care/commit/5c58624294080d89ca302781c5e074aeb0fe3735))

## [0.9.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.8.0...extension-v0.9.0) (2026-12-31)


### Features

* **daemon:** the `wsl-care` daemon's `status` command reports old versions that tools keep ([#280](https://github.com/oleksandrdubyna88/wsl_care/issues/280)) ([cebdbb1](https://github.com/oleksandrdubyna88/wsl_care/commit/cebdbb137589936832cd95d62dd0b6a26404316c))
* **extension:** a Settings page for the settings of the `wsl-care` daemon ([#278](https://github.com/oleksandrdubyna88/wsl_care/issues/278)) ([5b55cad](https://github.com/oleksandrdubyna88/wsl_care/commit/5b55cadcac717162d4d307963c207450cafc3d5a))
* **extension:** a short side panel for the chosen machine, the full view on the Logs page ([#274](https://github.com/oleksandrdubyna88/wsl_care/issues/274)) ([18a7d54](https://github.com/oleksandrdubyna88/wsl_care/commit/18a7d54e3968138800e4ea842e73e7ef65e82d69))
* **extension:** check and clean a server from the side panel ([#275](https://github.com/oleksandrdubyna88/wsl_care/issues/275)) ([18707af](https://github.com/oleksandrdubyna88/wsl_care/commit/18707afd7485cd7933fdf443b4c2090c7e6a1c81))
* **extension:** install and bundle daemon 0.8.0, and record its installation ([#282](https://github.com/oleksandrdubyna88/wsl_care/issues/282)) ([e14a7c9](https://github.com/oleksandrdubyna88/wsl_care/commit/e14a7c9a2b4f22a5a40bef660bf03d8b5d322c5b))
* **extension:** tell about an old daemon and about dry run, and install release 0.6.0 ([#262](https://github.com/oleksandrdubyna88/wsl_care/issues/262)) ([6784202](https://github.com/oleksandrdubyna88/wsl_care/commit/6784202e4c6a487ab1e853ef7779f9a257ebb082))
* **vscode:** every road to the daemon can be told which distro — a typed target, listDistros, a store per picked distro, WSL 1 refused (E18.W1a) ([#177](https://github.com/oleksandrdubyna88/wsl_care/issues/177)) ([2bbd8d3](https://github.com/oleksandrdubyna88/wsl_care/commit/2bbd8d30eb74b83e0169d20e182f4336fae872fb))

## [0.8.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.7.0...extension-v0.8.0) (2026-10-21)


### Features

* **daemon:** disk.volumeFree — every lettered Windows volume (E19.S1) ([#156](https://github.com/oleksandrdubyna88/wsl_care/issues/156)) ([c9be102](https://github.com/oleksandrdubyna88/wsl_care/commit/c9be1029e05b3abd8a884fc8e71c53fef4749d81))
* **tasks:** the Windows TEMP cleanup task, daemon side (WR-T2) ([#172](https://github.com/oleksandrdubyna88/wsl_care/issues/172)) ([bd6e642](https://github.com/oleksandrdubyna88/wsl_care/commit/bd6e642631309591834eb9e68f18919cef12a3d9))
* **vscode:** install and remove the Windows tasks from the panel (WR-E3) ([#166](https://github.com/oleksandrdubyna88/wsl_care/issues/166)) ([7e8ffec](https://github.com/oleksandrdubyna88/wsl_care/commit/7e8ffec0258d55854be9bda49389bc9ca3333798))
* **vscode:** one Task Scheduler read for the daemon's task folder, and the Windows tasks lines in the panel (WR-E2) ([5d7d193](https://github.com/oleksandrdubyna88/wsl_care/commit/5d7d193d0bcb6fa42b60f530f03811d9d957dc7f))
* **vscode:** run the Windows tasks now from the panel (WR-E4) ([#170](https://github.com/oleksandrdubyna88/wsl_care/issues/170)) ([2db20e5](https://github.com/oleksandrdubyna88/wsl_care/commit/2db20e50107378efa3730871844f26e3956a9cf1))
* **vscode:** wsl_care consumes the webview kit 0.2.0 — the pinned package, the webview bundle, the harness widened by the kit's DOM port (E18.W0) ([#171](https://github.com/oleksandrdubyna88/wsl_care/issues/171)) ([4d05137](https://github.com/oleksandrdubyna88/wsl_care/commit/4d051378c27af5e2a7df2eb7fa0677e7b079ee76))

## [0.7.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.6.0...extension-v0.7.0) (2026-10-17)


### Features

* **daemon:** A23 windowsTemp — the Windows %TEMP% cleanup, the engine's first Windows action (WR-T1) ([#155](https://github.com/oleksandrdubyna88/wsl_care/issues/155)) ([c74af46](https://github.com/oleksandrdubyna88/wsl_care/commit/c74af4641df177d0f3595af8abf02cbd0b4d0932))
* **daemon:** tasks run, the Job Object supervisor and exit 84 TaskEnded (WR-D3) ([#133](https://github.com/oleksandrdubyna88/wsl_care/issues/133)) ([281dd59](https://github.com/oleksandrdubyna88/wsl_care/commit/281dd59b816a64027e9e097d79ab00eea4aca31c))
* **daemon:** the failed-units verdict ignores a configured list, default getty@tty1.service ([#128](https://github.com/oleksandrdubyna88/wsl_care/issues/128)) ([6ec9623](https://github.com/oleksandrdubyna88/wsl_care/commit/6ec96235e3cb418e0a14e6caa3f4a496ddbfa8d0))
* **daemon:** Windows memory pressure — host.commit, host.compression, host.vmmem, one rule on both roads (E15.S5) ([#150](https://github.com/oleksandrdubyna88/wsl_care/issues/150)) ([6d68f00](https://github.com/oleksandrdubyna88/wsl_care/commit/6d68f00990f33a7e4120b9317429ec7b2d2e7a69))
* **extension:** read the bundled Windows daemon's status (E19.S2b) ([#157](https://github.com/oleksandrdubyna88/wsl_care/issues/157)) ([c922751](https://github.com/oleksandrdubyna88/wsl_care/commit/c92275150d84d56d076bac15e2930526c097e1ab))
* **vscode:** WindowsCareClient names the staged exe and types tasks render/stage/remove (WR-E1) ([#149](https://github.com/oleksandrdubyna88/wsl_care/issues/149)) ([80adc7f](https://github.com/oleksandrdubyna88/wsl_care/commit/80adc7ffc2ee33f0f033e64b4a0d5809ae545717))


### Bug Fixes

* **extension:** the vsix e-mail scan does not flag a systemd unit name (getty@tty1.service) ([#164](https://github.com/oleksandrdubyna88/wsl_care/issues/164)) ([11553fe](https://github.com/oleksandrdubyna88/wsl_care/commit/11553feb79d1d5d227a67d59b3de09b6cb7c3fbe))

## [0.6.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.5.0...extension-v0.6.0) (2026-10-12)


### Features

* **daemon:** the virtual disks and the hosting volume — gap, growth, free space (E15.S2) ([#111](https://github.com/oleksandrdubyna88/wsl_care/issues/111)) ([dd543b7](https://github.com/oleksandrdubyna88/wsl_care/commit/dd543b75b3c9881f57700540c52afe33bc6010d7))
* **extension:** E10.S2c — the Logs page names the archive runs, tested against run goldens the daemon's engine writes ([#114](https://github.com/oleksandrdubyna88/wsl_care/issues/114)) ([befb57a](https://github.com/oleksandrdubyna88/wsl_care/commit/befb57a07ece7ed9c068a821e7fe1a35eae784a1))


### Bug Fixes

* **extension:** an archive agent row reads as one line ([#120](https://github.com/oleksandrdubyna88/wsl_care/issues/120)) ([73e99f0](https://github.com/oleksandrdubyna88/wsl_care/commit/73e99f0202ed21ba5a58d57ed764bce060aba702))
* **extension:** the badge said once and coloured; a label and its value read as one text ([#121](https://github.com/oleksandrdubyna88/wsl_care/issues/121)) ([1a9d8f6](https://github.com/oleksandrdubyna88/wsl_care/commit/1a9d8f613fef8c1c922b377a7c6bb2e49837a8e7))
* **extension:** the badge says what is at risk ([#123](https://github.com/oleksandrdubyna88/wsl_care/issues/123)) ([32badfa](https://github.com/oleksandrdubyna88/wsl_care/commit/32badfa1f0e4ee693efdb26cd6138769836857ae))

## [0.5.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.4.0...extension-v0.5.0) (2026-10-11)


### Features

* **extension:** Stop client-gone relays, the panel's A21 button (E14 S7b.2b) ([#100](https://github.com/oleksandrdubyna88/wsl_care/issues/100)) ([8ccece6](https://github.com/oleksandrdubyna88/wsl_care/commit/8ccece645dd00b72b0b28226232884222aa4a560))
* **extension:** Windows Time elevated runs use the PowerShell 7 resolver; the panel names each engine ([#104](https://github.com/oleksandrdubyna88/wsl_care/issues/104)) ([8e5185d](https://github.com/oleksandrdubyna88/wsl_care/commit/8e5185ddc18712a9bf2580962cb8f9220265ef91))

## [0.4.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.3.1...extension-v0.4.0) (2026-10-11)


### Features

* **daemon:** A21 ends client-gone interop relays with SIGTERM only (E14 S7b.2) ([#91](https://github.com/oleksandrdubyna88/wsl_care/issues/91)) ([9d23dc1](https://github.com/oleksandrdubyna88/wsl_care/commit/9d23dc16d82e77ae259f2604c686c2c26f8d7bbf))
* **extension:** a GPU that dropped out of Windows is an alert at the top of the panel, and a disabled one has Enable &lt;GPU&gt; (story G1) ([#98](https://github.com/oleksandrdubyna88/wsl_care/issues/98)) ([ff576fc](https://github.com/oleksandrdubyna88/wsl_care/commit/ff576fccaabade6a2af0f7153f14740865a9e626))
* **extension:** E10.S1a — the archive folder, one user-layer writer, the panel's archive section ([#88](https://github.com/oleksandrdubyna88/wsl_care/issues/88)) ([6c5f148](https://github.com/oleksandrdubyna88/wsl_care/commit/6c5f148f3df096059fc756cb47901c441773ca62))
* **extension:** E10.S1b — Archive now, the daemon's A13 through the cleanup controller from a panel button ([#92](https://github.com/oleksandrdubyna88/wsl_care/issues/92)) ([7198f25](https://github.com/oleksandrdubyna88/wsl_care/commit/7198f252e556db9535c0b132096a2190afc12ba1))
* **extension:** E10.S2a — the Archive page, browse only, over the `wsl-care` daemon's `archive list` command ([#96](https://github.com/oleksandrdubyna88/wsl_care/issues/96)) ([b69deaa](https://github.com/oleksandrdubyna88/wsl_care/commit/b69deaac3049a3e42799fac66a5c33dd1d5c1124))

## [0.3.1](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.3.0...extension-v0.3.1) (2026-10-10)


### Bug Fixes

* **extension:** a freshly installed Windows Time guard reads as installed — durations compared by value ([#77](https://github.com/oleksandrdubyna88/wsl_care/issues/77)) ([242e05d](https://github.com/oleksandrdubyna88/wsl_care/commit/242e05d042da0599b35a62e9fde0daf56510f175))

## [0.3.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.2.0...extension-v0.3.0) (2026-10-09)


### Features

* **daemon:** A19 stops idle MCP servers - a button and the timer, by pid and start (E14 S2a) ([#55](https://github.com/oleksandrdubyna88/wsl_care/issues/55)) ([bd85fd3](https://github.com/oleksandrdubyna88/wsl_care/commit/bd85fd368f91d298f812704028b82231fad07e1c))
* **daemon:** E9 — the AI-session archive (E9.S0–E9.S5) ([#69](https://github.com/oleksandrdubyna88/wsl_care/issues/69)) ([eb498eb](https://github.com/oleksandrdubyna88/wsl_care/commit/eb498eb6571986ad42ba84edc068fb92ffffd5f9))
* **daemon:** memory and swap before the evening - a report (E14 S5) ([#63](https://github.com/oleksandrdubyna88/wsl_care/issues/63)) ([9544809](https://github.com/oleksandrdubyna88/wsl_care/commit/954480969a4840f08c7d70aa456e335dcd5d0459))
* **daemon:** the machine-busy signal - the `wsl-care` daemon's `busy` command and the pressure.cpu/io verdicts (E14 S6) ([#62](https://github.com/oleksandrdubyna88/wsl_care/issues/62)) ([513238a](https://github.com/oleksandrdubyna88/wsl_care/commit/513238a6fecfd44981c73ae3792ef2705019183f))
* **extension:** the Windows Time guard — one SYSTEM scheduled task that restarts w32time and resyncs ([#56](https://github.com/oleksandrdubyna88/wsl_care/issues/56)) ([a7df216](https://github.com/oleksandrdubyna88/wsl_care/commit/a7df21696974e550985dd5a0eadaba36a4542c1f))
* **extension:** the Windows Time guard's fifth trigger - a start-type change (SCM 7040 for W32Time) ([#59](https://github.com/oleksandrdubyna88/wsl_care/issues/59)) ([98dc374](https://github.com/oleksandrdubyna88/wsl_care/commit/98dc374873dcf75735a928ad6d24fe8021ef8cbd))


### Bug Fixes

* the Windows Time guard — which clock is wrong, A16 never steps to a wrong host, Start Windows Time ([#53](https://github.com/oleksandrdubyna88/wsl_care/issues/53)) ([fc8efff](https://github.com/oleksandrdubyna88/wsl_care/commit/fc8efff814cbf48b7deccc8ff13756f2c30a6d42))

## [0.2.0](https://github.com/oleksandrdubyna88/wsl_care/compare/extension-v0.1.0...extension-v0.2.0) (2026-10-08)


### Features

* **extension:** A4's shown-list cap follows the daemon's published maxShownNames ([1afbb64](https://github.com/oleksandrdubyna88/wsl_care/commit/1afbb648547d18dcc74784209097c71cdc09bfc3))
* **extension:** every E6 number is an application-scoped setting with its range and default ([a15a7d1](https://github.com/oleksandrdubyna88/wsl_care/commit/a15a7d18b7af81fa988b3c25618347d131a513ba))
* **extension:** how many past results Last cleanup lists is a setting - wslCare.cleanup.resultsKept ([a7ba6bf](https://github.com/oleksandrdubyna88/wsl_care/commit/a7ba6bf82f5a62d97e924c13390b924b14baf251))
* **extension:** mirrored daemon values read from the daemon; the follower's internals and the list ceiling as settings ([ad35ded](https://github.com/oleksandrdubyna88/wsl_care/commit/ad35ded9eba885986f7ed8eab2821f2457cb231b))
* **extension:** take in E7's daemon half ([#17](https://github.com/oleksandrdubyna88/wsl_care/issues/17)) - status.limits from its contract, exit 81, A18 button-only ([832c11f](https://github.com/oleksandrdubyna88/wsl_care/commit/832c11f1fa217d438655b5723214308a4a457306))
* **extension:** the cleanup buttons in the panel, their state from the daemon (E6.S3) ([b6120c4](https://github.com/oleksandrdubyna88/wsl_care/commit/b6120c4386729f37bdce3d018378bca4147ec59d))
* **extension:** the cleanup host transaction - modals, expiry, one confirm, retry (E6.S3) ([7ac163d](https://github.com/oleksandrdubyna88/wsl_care/commit/7ac163dd45144d20e6a4add7e0592da008ae439f))
* **extension:** the E6 strings follow the rename to AI OS Care ([29d16be](https://github.com/oleksandrdubyna88/wsl_care/commit/29d16bed86de03da5aec9d3939a23a5f23b434bd))
* **extension:** the Logs page's host side and its WebviewPanel - persisted period, closed reads, Logs buttons (E6.S4) ([a8a6e38](https://github.com/oleksandrdubyna88/wsl_care/commit/a8a6e38863e9d24c596a86f5a8f2f50637a8cf9b))
* **extension:** the Logs page's periods, its closed message set and the shared format module (E6.S4) ([6334aa5](https://github.com/oleksandrdubyna88/wsl_care/commit/6334aa5c3f155520af7eec8d05e7289d8928c5c0))
* **extension:** the Logs page's view and page script - every block read from the answers, nothing computed (E6.S4) ([43683b6](https://github.com/oleksandrdubyna88/wsl_care/commit/43683b65b72065db56c4e69343f7493f8f5d4cc3))
* **extension:** the logs read - logs --from --to --json, unprivileged, through the client and the strict fake (E6.S4) ([a753be8](https://github.com/oleksandrdubyna88/wsl_care/commit/a753be856c7d367923536854e6a6b70b48a0a2dc))
* **extension:** the root boundary - one module spells root argv, one controller holds it ([f0b40c8](https://github.com/oleksandrdubyna88/wsl_care/commit/f0b40c870311243d49d2eb5137c938b88e881b28))
* **extension:** the run reads, the cleanup journal and the durable poll (E6.S3) ([f9f4e5d](https://github.com/oleksandrdubyna88/wsl_care/commit/f9f4e5d12e04be7cd2a037c0544f7143d46a45da))
* **extension:** the runner seam takes stdin, and every daemon exit code has a name ([22f149b](https://github.com/oleksandrdubyna88/wsl_care/commit/22f149bda1955f1c2023a32a498c758eec7e8181))
* **release:** the actions minimum, and the first public extension kept root-free by its tags ([e6d2efa](https://github.com/oleksandrdubyna88/wsl_care/commit/e6d2efa54d0f6b31531ad1930c9720a515be3d14))


### Bug Fixes

* **daemon:** the PR [#11](https://github.com/oleksandrdubyna88/wsl_care/issues/11) retro round — accepted runs wait, traces kept, derived success exits ([#43](https://github.com/oleksandrdubyna88/wsl_care/issues/43)) ([7e65e16](https://github.com/oleksandrdubyna88/wsl_care/commit/7e65e16cf16823c1af29dcb5251c6822f9263723))
* **daemon:** the PR [#16](https://github.com/oleksandrdubyna88/wsl_care/issues/16) retro round — an unknown kind is read as unknown, never guessed ([#44](https://github.com/oleksandrdubyna88/wsl_care/issues/44)) ([05ec294](https://github.com/oleksandrdubyna88/wsl_care/commit/05ec2944796e891abfccc29815d7633787f6010e))
* **extension:** a run read asked after a distro switch never joins the previous distribution's ([9cadb1f](https://github.com/oleksandrdubyna88/wsl_care/commit/9cadb1fc2335c3d5d646eb973f7eac8a4ae88b98))
* **extension:** after rebasing onto main (§15o, [#16](https://github.com/oleksandrdubyna88/wsl_care/issues/16)) - the fallback prefixes are the contract's; kind wins over a prefix ([de10ef6](https://github.com/oleksandrdubyna88/wsl_care/commit/de10ef659647f50c509d6c9f38c21a949c46abd3))
* **extension:** E6.S2 review round - certain exits, who follows, one confirm per preview, no WSLENV for root ([cda1439](https://github.com/oleksandrdubyna88/wsl_care/commit/cda1439ebb6f6409c72566a961950c50f83ef4e9))
* **extension:** E6.S3 review - notifications cannot carry a command link; one row per Clean; the modal is the confirm's ids ([1443043](https://github.com/oleksandrdubyna88/wsl_care/commit/1443043f1fa9267cf592199673607cdee4cb7952))
* **extension:** E6.S3 review - the cleanup journal shared by windows: merge, tombstones, refusal when full, real instants ([428c1d4](https://github.com/oleksandrdubyna88/wsl_care/commit/428c1d4df8a9487907b5917f9f0ad161b50beded))
* **extension:** E6.S3 review - the durable poll ends nothing on no evidence, matches the daemon's real lines, never sticks ([38aaf9e](https://github.com/oleksandrdubyna88/wsl_care/commit/38aaf9e22cbff44c4f575f283be36bf46dbdac7a))
* **extension:** E6.S4 review - run reads name their CLI verb in a table; an act line is never a full check's (K2, C7) ([43abc35](https://github.com/oleksandrdubyna88/wsl_care/commit/43abc35447ded991688d1d199c5ab57953279cfd))
* **extension:** E6.S4 review - the Logs page shows no unreadable history as fact, keeps its window, inputs and one panel ([ca2e560](https://github.com/oleksandrdubyna88/wsl_care/commit/ca2e56040589b412299c2fdb8b5ca85f1eca1e0e))
* **extension:** every host ceiling above the daemon's worst case for its call (plan §15q N-1-N-3) ([c73d096](https://github.com/oleksandrdubyna88/wsl_care/commit/c73d0968aee7fbafcd4dfb0b129729590eccf69b))
* **extension:** Install daemon installs daemon 0.1.2, apart from the 0.1.0 render minimum ([26b360b](https://github.com/oleksandrdubyna88/wsl_care/commit/26b360b0fd3a2ec46fdefcb6b3d5ffff8bcad8d6))
* **extension:** Install daemon keeps installing 0.1.2 beside the E6 actions minimum ([ea4b323](https://github.com/oleksandrdubyna88/wsl_care/commit/ea4b3234650fabc85065296ae66b1d6ca9d9639a))
* **extension:** match a full check's history line by kind first (plan §15o, the extension half) ([6484136](https://github.com/oleksandrdubyna88/wsl_care/commit/6484136c910dfb0021776b3a8c73c0199bb0852d))
* **extension:** mirror daemon [#38](https://github.com/oleksandrdubyna88/wsl_care/issues/38)'s MCP limits; status's worst case waits the MCP CPU window and log listing ([cb9fb45](https://github.com/oleksandrdubyna88/wsl_care/commit/cb9fb459b433a5480695d809114d6d0ff12c9100))
* **extension:** the .vsix leak check leaves a CI service account out instead of reading it as a person ([#51](https://github.com/oleksandrdubyna88/wsl_care/issues/51)) ([36a34fc](https://github.com/oleksandrdubyna88/wsl_care/commit/36a34fc3fdc9cd36e213c65bc466ae7a4306e0c7))
* **extension:** the cleanup follower's status is stamped with the current target's round ([8a4596e](https://github.com/oleksandrdubyna88/wsl_care/commit/8a4596e5ae4a85e8f8eea855e1ee05382678ec22))
* **release:** the actions minimum may never be below the render minimum (coai E6.S2 code round [#0](https://github.com/oleksandrdubyna88/wsl_care/issues/0)) ([735dec6](https://github.com/oleksandrdubyna88/wsl_care/commit/735dec6dd1dc865f25ddf3dc099232079560eb9e))

## 0.1.0 (2026-10-06)


### Features

* **extension:** Install daemon, the universal .vsix with its leak checks, Marketplace metadata (E5.S3) ([8b972f3](https://github.com/oleksandrdubyna88/wsl_care/commit/8b972f3bbf1f6efbe2d275ce956bf79780b9d43c))
* **extension:** measure wsl.exe, then the extension skeleton, its client, a strict fake and CI (E5.S1) ([fa3ffb4](https://github.com/oleksandrdubyna88/wsl_care/commit/fa3ffb472586bbd958aa5bd4ec1d0d48cbe480b9))
* **extension:** rename to AI OS Care (id ai-os-care) ([c61ec98](https://github.com/oleksandrdubyna88/wsl_care/commit/c61ec988b75aedd7ab5a18b19346a2eeb144f35c))
* **extension:** status bar, a read-only panel from one field map, focused-window polling, page harness and test-electron (E5.S2) ([62ae508](https://github.com/oleksandrdubyna88/wsl_care/commit/62ae5089854499528dd7ade906a7cc514c52022e))


### Bug Fixes

* **extension:** a wslCare.distro switch never shows one distribution's answers under another (retro of [#9](https://github.com/oleksandrdubyna88/wsl_care/issues/9)) ([#23](https://github.com/oleksandrdubyna88/wsl_care/issues/23)) ([7696d80](https://github.com/oleksandrdubyna88/wsl_care/commit/7696d80c7c6a4834a259cdef71e861612b120ec0))
* **extension:** the E5 code round — a signing job of its own, the minimum daemon as an artefact, safe re-runs, and five client fixes ([b21aa77](https://github.com/oleksandrdubyna88/wsl_care/commit/b21aa77aa6df3eea984063221502744cc28eb611))
