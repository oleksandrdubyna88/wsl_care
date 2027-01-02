# Changelog

## [0.15.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.14.0...daemon-v0.15.0) (2027-01-02)


### Features

* **daemon:** the Windows TEMP cleanup counts the entries that a program still uses ([#356](https://github.com/oleksandrdubyna88/wsl_care/issues/356)) ([cc956a7](https://github.com/oleksandrdubyna88/wsl_care/commit/cc956a792bcec5413964a124725cf766908e41b6)), closes [#355](https://github.com/oleksandrdubyna88/wsl_care/issues/355)
* **extension:** install and bundle daemon 0.14.0, and record its installation ([#351](https://github.com/oleksandrdubyna88/wsl_care/issues/351)) ([d2f200b](https://github.com/oleksandrdubyna88/wsl_care/commit/d2f200b06c354dfba6d68d640f111d06d4345c91))

## [0.14.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.13.0...daemon-v0.14.0) (2027-01-02)


### Features

* **daemon:** judge the large blocks the kernel can really use, and say when failed allocations keep coming back ([#340](https://github.com/oleksandrdubyna88/wsl_care/issues/340)) ([f90b44b](https://github.com/oleksandrdubyna88/wsl_care/commit/f90b44b48c369f9908ba61eb87192f3b025f1423))
* **daemon:** name more folders with repositories for the report of build output ([#342](https://github.com/oleksandrdubyna88/wsl_care/issues/342)) ([14d07e6](https://github.com/oleksandrdubyna88/wsl_care/commit/14d07e643130c944f324c9b7cc63d861f1b9ed95))
* **daemon:** the Windows program notices a full volume within minutes ([#343](https://github.com/oleksandrdubyna88/wsl_care/issues/343)) ([f2044f5](https://github.com/oleksandrdubyna88/wsl_care/commit/f2044f5949821bbbd44cf23019df5c6f71294a59))
* **extension:** install and bundle daemon 0.13.0, and record its installation ([#338](https://github.com/oleksandrdubyna88/wsl_care/issues/338)) ([4d95011](https://github.com/oleksandrdubyna88/wsl_care/commit/4d95011f81ad78bff837248601e7b7bf38f96baf))

## [0.13.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.12.0...daemon-v0.13.0) (2027-01-02)


### Features

* **daemon:** compact the memory within five minutes of a failed kernel allocation ([#329](https://github.com/oleksandrdubyna88/wsl_care/issues/329)) ([8b4ccc6](https://github.com/oleksandrdubyna88/wsl_care/commit/8b4ccc68c45098eb16a1d76384ed7d7a64345525))
* **daemon:** judge disk health, disk errors and the display adapters ([#332](https://github.com/oleksandrdubyna88/wsl_care/issues/332)) ([f1aa7f6](https://github.com/oleksandrdubyna88/wsl_care/commit/f1aa7f66b3bb58759d5a16731a7a8e184694c0df))
* **daemon:** the daemon reports what wsl-care itself costs ([#335](https://github.com/oleksandrdubyna88/wsl_care/issues/335)) ([339a5b1](https://github.com/oleksandrdubyna88/wsl_care/commit/339a5b13781df15b5553fd8cda99086d95878f9a))
* **extension:** install and bundle daemon 0.12.0, and record its installation ([#330](https://github.com/oleksandrdubyna88/wsl_care/issues/330)) ([7d08ab8](https://github.com/oleksandrdubyna88/wsl_care/commit/7d08ab8fb1affe34bf26585d37c2085174706242))


### Bug Fixes

* **daemon:** the build folder check says when there is no folder to measure ([#334](https://github.com/oleksandrdubyna88/wsl_care/issues/334)) ([087ff23](https://github.com/oleksandrdubyna88/wsl_care/commit/087ff2379bdd97f1130e10423016f5a7685e4032))
* **daemon:** the first opening of the log database waits for another program ([#336](https://github.com/oleksandrdubyna88/wsl_care/issues/336)) ([0566f89](https://github.com/oleksandrdubyna88/wsl_care/commit/0566f896812f6ab6636e8753a6418bd394883462))

## [0.12.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.11.0...daemon-v0.12.0) (2027-01-02)


### Features

* **daemon:** clean old bin and obj folders under ~/git (A24, off by default) ([#318](https://github.com/oleksandrdubyna88/wsl_care/issues/318)) ([66874a0](https://github.com/oleksandrdubyna88/wsl_care/commit/66874a03716f675a743c9a3b58eb9a7bf3278043))
* **extension:** install and bundle daemon 0.11.0, and record its installation ([#313](https://github.com/oleksandrdubyna88/wsl_care/issues/313)) ([d7e2504](https://github.com/oleksandrdubyna88/wsl_care/commit/d7e25043ee6fd87a63e9f6ba6213998658ebede6))


### Bug Fixes

* a copy of the log database to a NAS waits out a short refusal and never publishes an incomplete database ([#323](https://github.com/oleksandrdubyna88/wsl_care/issues/323)) ([5270085](https://github.com/oleksandrdubyna88/wsl_care/commit/5270085b697197dfddd675a75df2ab47c8314c39))

## [0.11.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.10.0...daemon-v0.11.0) (2027-01-01)


### Features

* a copied server gets an id of its own with source renew ([#285](https://github.com/oleksandrdubyna88/wsl_care/issues/285)) ([#311](https://github.com/oleksandrdubyna88/wsl_care/issues/311)) ([6a4c8ac](https://github.com/oleksandrdubyna88/wsl_care/commit/6a4c8ac1095cf1efebbca4a3db5e6afaf10ff499))
* **daemon:** the wsl-care daemon's runs export command gives its runs to a collector of many machines ([#304](https://github.com/oleksandrdubyna88/wsl_care/issues/304)) ([5c5078c](https://github.com/oleksandrdubyna88/wsl_care/commit/5c5078c7888f225051697f6e0eaf789270bdd5d0))
* **daemon:** the wsl-care daemon's store commands keep the runs of many machines in one database ([#305](https://github.com/oleksandrdubyna88/wsl_care/issues/305)) ([82960e0](https://github.com/oleksandrdubyna88/wsl_care/commit/82960e03a285f4465f0dbf519cdc5094f54458f0))
* **daemon:** the wsl-care daemon's store commands move the database and merge a backup into it ([#307](https://github.com/oleksandrdubyna88/wsl_care/issues/307)) ([5c6f13b](https://github.com/oleksandrdubyna88/wsl_care/commit/5c6f13b820212dc4a5463e25702f43722b28b7d1))
* **extension:** install and bundle daemon 0.10.0 ([#301](https://github.com/oleksandrdubyna88/wsl_care/issues/301)) ([8dc0804](https://github.com/oleksandrdubyna88/wsl_care/commit/8dc0804aed8a61f5c6b8b55d2ce58c7a7da285f3))
* several PCs keep one database of runs in a shared folder ([#285](https://github.com/oleksandrdubyna88/wsl_care/issues/285)) ([#308](https://github.com/oleksandrdubyna88/wsl_care/issues/308)) ([4882a42](https://github.com/oleksandrdubyna88/wsl_care/commit/4882a42eb748ed53ee2c1d200ebf502d428daf26))
* the runs of a collected machine are read from the database ([#285](https://github.com/oleksandrdubyna88/wsl_care/issues/285)) ([#310](https://github.com/oleksandrdubyna88/wsl_care/issues/310)) ([9f8527a](https://github.com/oleksandrdubyna88/wsl_care/commit/9f8527a929ba22ae149d764ecc32799f42e9dd84))

## [0.10.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.9.0...daemon-v0.10.0) (2027-01-01)


### Features

* **extension:** a Machines page that installs, updates and checks the daemon everywhere ([#291](https://github.com/oleksandrdubyna88/wsl_care/issues/291)) ([f31897e](https://github.com/oleksandrdubyna88/wsl_care/commit/f31897ef66ec6ac735100bbebfc20bcaa28ca9c2))
* **extension:** install and bundle daemon 0.9.0, and record its installation ([#292](https://github.com/oleksandrdubyna88/wsl_care/issues/292)) ([391d7e7](https://github.com/oleksandrdubyna88/wsl_care/commit/391d7e7efe2462bff100f7f363d311dcfa02d757))


### Bug Fixes

* **daemon:** a plain Linux server is not asked about Windows, and shows that it needs a restart ([#294](https://github.com/oleksandrdubyna88/wsl_care/issues/294)) ([eaca66f](https://github.com/oleksandrdubyna88/wsl_care/commit/eaca66f129994527a16994a2e22d058dd79d1727))
* **daemon:** the archive takes the sessions that an administrator's elevated agent made ([#298](https://github.com/oleksandrdubyna88/wsl_care/issues/298)) ([954c0ec](https://github.com/oleksandrdubyna88/wsl_care/commit/954c0ece51903ba8cdb41b46650d6483fdd2b828))
* the daily folder walk reads the worktrees once, and a cut walk is only a lower bound ([#296](https://github.com/oleksandrdubyna88/wsl_care/issues/296)) ([7794e55](https://github.com/oleksandrdubyna88/wsl_care/commit/7794e55f2bc76dbe3c07f7fbe344cf8702dd89ba))

## [0.9.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.8.0...daemon-v0.9.0) (2026-12-31)


### Features

* **daemon:** the `wsl-care` daemon's `status` command reports old versions that tools keep ([#280](https://github.com/oleksandrdubyna88/wsl_care/issues/280)) ([cebdbb1](https://github.com/oleksandrdubyna88/wsl_care/commit/cebdbb137589936832cd95d62dd0b6a26404316c))
* **daemon:** the daemon installs its own newer releases ([#287](https://github.com/oleksandrdubyna88/wsl_care/issues/287)) ([edb2bd5](https://github.com/oleksandrdubyna88/wsl_care/commit/edb2bd5f3d5176c8828c57c177a2065085a379b8))
* **extension:** a Settings page for the settings of the `wsl-care` daemon ([#278](https://github.com/oleksandrdubyna88/wsl_care/issues/278)) ([5b55cad](https://github.com/oleksandrdubyna88/wsl_care/commit/5b55cadcac717162d4d307963c207450cafc3d5a))
* **extension:** install and bundle daemon 0.8.0, and record its installation ([#282](https://github.com/oleksandrdubyna88/wsl_care/issues/282)) ([e14a7c9](https://github.com/oleksandrdubyna88/wsl_care/commit/e14a7c9a2b4f22a5a40bef660bf03d8b5d322c5b))


### Bug Fixes

* **daemon:** no secret in the kept text of a command, its error, a refusal or a kernel line ([#286](https://github.com/oleksandrdubyna88/wsl_care/issues/286)) ([9830064](https://github.com/oleksandrdubyna88/wsl_care/commit/983006406526d394a87ae1398523f9e4446e4616))
* **daemon:** sign the release in a job that builds nothing, and always finish putting an update back ([#290](https://github.com/oleksandrdubyna88/wsl_care/issues/290)) ([f819c27](https://github.com/oleksandrdubyna88/wsl_care/commit/f819c27dbf8da14a9148d1539f7e30f13f26702d))
* **daemon:** the timer cleans a server with several login accounts ([#289](https://github.com/oleksandrdubyna88/wsl_care/issues/289)) ([7ace5dd](https://github.com/oleksandrdubyna88/wsl_care/commit/7ace5dde7f10261c8c2eb2a98d8e3eacfc069d35))

## [0.8.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.7.0...daemon-v0.8.0) (2026-12-31)


### Features

* **daemon:** report the disk and the memory of WSL containers ([#273](https://github.com/oleksandrdubyna88/wsl_care/issues/273)) ([a426858](https://github.com/oleksandrdubyna88/wsl_care/commit/a426858374cd7fbf630cadd381b028e799d29043))
* **daemon:** report whose memory ran out, forgotten programs, a needed restart and build output that grew ([#267](https://github.com/oleksandrdubyna88/wsl_care/issues/267)) ([c8a848d](https://github.com/oleksandrdubyna88/wsl_care/commit/c8a848db5cb1f5c8eadd86b0bb93ef001db5f94a))
* **daemon:** say when a newer daemon release is published ([#268](https://github.com/oleksandrdubyna88/wsl_care/issues/268)) ([0064081](https://github.com/oleksandrdubyna88/wsl_care/commit/0064081ce0ed4e4efe2e05fa3415f50b92d05e65))
* **daemon:** say who is in swap, which large container has no memory limit, and that /tmp overflows ([#269](https://github.com/oleksandrdubyna88/wsl_care/issues/269)) ([a93e497](https://github.com/oleksandrdubyna88/wsl_care/commit/a93e497cf1527920966f76023653ecc837971a44))


### Bug Fixes

* **daemon:** count a sample's age to the instant it was read, and skip what a machine does not have ([#265](https://github.com/oleksandrdubyna88/wsl_care/issues/265)) ([1956f1f](https://github.com/oleksandrdubyna88/wsl_care/commit/1956f1f6a40d4c7b81c4433a12a2bd404cd87355))
* **daemon:** no alarm about a follower without Docker, nor about a swap as large as its key ([#271](https://github.com/oleksandrdubyna88/wsl_care/issues/271)) ([4963d6f](https://github.com/oleksandrdubyna88/wsl_care/commit/4963d6f6238924be1dae5a7fb3c5c54481e639b0))

## [0.7.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.6.0...daemon-v0.7.0) (2026-12-31)


### Features

* **daemon:** A5 never selects a compose project's container (E21.S1 / DH-2) ([#160](https://github.com/oleksandrdubyna88/wsl_care/issues/160)) ([1dfeb6e](https://github.com/oleksandrdubyna88/wsl_care/commit/1dfeb6e8777a4fe84ca663fd5a01cd059ef42561))
* **daemon:** run on a Linux server that is not WSL ([#263](https://github.com/oleksandrdubyna88/wsl_care/issues/263)) ([8fd8a48](https://github.com/oleksandrdubyna88/wsl_care/commit/8fd8a48a540dedd86e2393a1c6f2eada9284959e))
* **daemon:** three read-only git questions for the worktree report (E19.S4) ([#159](https://github.com/oleksandrdubyna88/wsl_care/issues/159)) ([a48263c](https://github.com/oleksandrdubyna88/wsl_care/commit/a48263c7252e18e23afb1a8be3e6ac1e446495fa))
* **tasks:** the Windows TEMP cleanup task, daemon side (WR-T2) ([#172](https://github.com/oleksandrdubyna88/wsl_care/issues/172)) ([bd6e642](https://github.com/oleksandrdubyna88/wsl_care/commit/bd6e642631309591834eb9e68f18919cef12a3d9))

## [0.6.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.5.0...daemon-v0.6.0) (2026-10-21)


### Features

* **daemon:** A23 windowsTemp — the Windows %TEMP% cleanup, the engine's first Windows action (WR-T1) ([#155](https://github.com/oleksandrdubyna88/wsl_care/issues/155)) ([c74af46](https://github.com/oleksandrdubyna88/wsl_care/commit/c74af4641df177d0f3595af8abf02cbd0b4d0932))
* **daemon:** disk.volumeFree — every lettered Windows volume (E19.S1) ([#156](https://github.com/oleksandrdubyna88/wsl_care/issues/156)) ([c9be102](https://github.com/oleksandrdubyna88/wsl_care/commit/c9be1029e05b3abd8a884fc8e71c53fef4749d81))
* **daemon:** one redaction rule for every command line the daemon shows (E15.S7) ([#161](https://github.com/oleksandrdubyna88/wsl_care/issues/161)) ([5b558d2](https://github.com/oleksandrdubyna88/wsl_care/commit/5b558d2fb72f885b16aded9c7ec88d66f7b40e24))
* **daemon:** the Windows worktree report without git (E19.S3) ([#158](https://github.com/oleksandrdubyna88/wsl_care/issues/158)) ([1096f8f](https://github.com/oleksandrdubyna88/wsl_care/commit/1096f8f16d413c7bf814c097ddbaf30e333f15a1))
* **daemon:** Windows memory pressure — host.commit, host.compression, host.vmmem, one rule on both roads (E15.S5) ([#150](https://github.com/oleksandrdubyna88/wsl_care/issues/150)) ([6d68f00](https://github.com/oleksandrdubyna88/wsl_care/commit/6d68f00990f33a7e4120b9317429ec7b2d2e7a69))
* **health:** the `wsl-care` daemon's disk script runs under the verified MSI PowerShell 7, else 5.1 (E15.S1b) ([#151](https://github.com/oleksandrdubyna88/wsl_care/issues/151)) ([a432e97](https://github.com/oleksandrdubyna88/wsl_care/commit/a432e9708aedf07168a63f80cab01da8c5d5b6e4))
* **vscode:** install and remove the Windows tasks from the panel (WR-E3) ([#166](https://github.com/oleksandrdubyna88/wsl_care/issues/166)) ([7e8ffec](https://github.com/oleksandrdubyna88/wsl_care/commit/7e8ffec0258d55854be9bda49389bc9ca3333798))
* **vscode:** wsl_care consumes the webview kit 0.2.0 — the pinned package, the webview bundle, the harness widened by the kit's DOM port (E18.W0) ([#171](https://github.com/oleksandrdubyna88/wsl_care/issues/171)) ([4d05137](https://github.com/oleksandrdubyna88/wsl_care/commit/4d051378c27af5e2a7df2eb7fa0677e7b079ee76))


### Bug Fixes

* **extension:** the vsix e-mail scan does not flag a systemd unit name (getty@tty1.service) ([#164](https://github.com/oleksandrdubyna88/wsl_care/issues/164)) ([11553fe](https://github.com/oleksandrdubyna88/wsl_care/commit/11553feb79d1d5d227a67d59b3de09b6cb7c3fbe))

## [0.5.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.4.0...daemon-v0.5.0) (2026-10-15)


### Features

* **daemon:** A13 runs despite the load after archive.maxDeferHours ([#134](https://github.com/oleksandrdubyna88/wsl_care/issues/134)) ([ac70fa6](https://github.com/oleksandrdubyna88/wsl_care/commit/ac70fa6361837249150c1371e4ad2bb844e3c23e))
* **daemon:** tasks render, the windowsTasks keys and DryRunWindow.Peek (WR-D1) ([#124](https://github.com/oleksandrdubyna88/wsl_care/issues/124)) ([0f0b921](https://github.com/oleksandrdubyna88/wsl_care/commit/0f0b9219f64599ed97bd498537059001c7e7b34d))
* **daemon:** tasks run, the Job Object supervisor and exit 84 TaskEnded (WR-D3) ([#133](https://github.com/oleksandrdubyna88/wsl_care/issues/133)) ([281dd59](https://github.com/oleksandrdubyna88/wsl_care/commit/281dd59b816a64027e9e097d79ab00eea4aca31c))
* **daemon:** tasks stage and tasks stage --remove, the staged copy and its sweep (WR-D2) ([#137](https://github.com/oleksandrdubyna88/wsl_care/issues/137)) ([fce407f](https://github.com/oleksandrdubyna88/wsl_care/commit/fce407f80af04e44145aee0bb77932ade27ea746))
* **daemon:** the archive body of tasks run archive — dry previews, real runs, no run lock (WR-D5) ([#147](https://github.com/oleksandrdubyna88/wsl_care/issues/147)) ([3386660](https://github.com/oleksandrdubyna88/wsl_care/commit/3386660cec397c36c1c1f071196eb62688162bf6))
* **daemon:** the failed-units verdict ignores a configured list, default getty@tty1.service ([#128](https://github.com/oleksandrdubyna88/wsl_care/issues/128)) ([6ec9623](https://github.com/oleksandrdubyna88/wsl_care/commit/6ec96235e3cb418e0a14e6caa3f4a496ddbfa8d0))
* **daemon:** the virtual disks and the hosting volume — gap, growth, free space (E15.S2) ([#111](https://github.com/oleksandrdubyna88/wsl_care/issues/111)) ([dd543b7](https://github.com/oleksandrdubyna88/wsl_care/commit/dd543b75b3c9881f57700540c52afe33bc6010d7))
* **daemon:** the Windows disk script, a second fixed interop script read by the full run (E15.S1) ([#99](https://github.com/oleksandrdubyna88/wsl_care/issues/99)) ([1087861](https://github.com/oleksandrdubyna88/wsl_care/commit/1087861f3844a782ff17e9e992a653845cf070c8))
* **daemon:** the Windows watch, the ledger lock and the retention sweep (WR-D4) ([#144](https://github.com/oleksandrdubyna88/wsl_care/issues/144)) ([b741a93](https://github.com/oleksandrdubyna88/wsl_care/commit/b741a9342ff42724016a68de067a1d30f9d94fd4))
* **extension:** E10.S2b — Restore from the Archive page through the root road, over the `wsl-care` daemon's `act A20` ([#105](https://github.com/oleksandrdubyna88/wsl_care/issues/105)) ([28343e0](https://github.com/oleksandrdubyna88/wsl_care/commit/28343e07298267b0ddc0c60361aa6e74fc560575))
* **extension:** E10.S2c — the Logs page names the archive runs, tested against run goldens the daemon's engine writes ([#114](https://github.com/oleksandrdubyna88/wsl_care/issues/114)) ([befb57a](https://github.com/oleksandrdubyna88/wsl_care/commit/befb57a07ece7ed9c068a821e7fe1a35eae784a1))
* **extension:** Stop client-gone relays, the panel's A21 button (E14 S7b.2b) ([#100](https://github.com/oleksandrdubyna88/wsl_care/issues/100)) ([8ccece6](https://github.com/oleksandrdubyna88/wsl_care/commit/8ccece645dd00b72b0b28226232884222aa4a560))
* **install:** record the distro name through a validated --distro-name argument (E15.S2b) ([#126](https://github.com/oleksandrdubyna88/wsl_care/issues/126)) ([6314311](https://github.com/oleksandrdubyna88/wsl_care/commit/631431155e2952039dcc532034bd04f7c4c0b133))
* **tests:** local test runs take at most 8 workers, at lowered CPU priority ([#102](https://github.com/oleksandrdubyna88/wsl_care/issues/102)) ([baab38e](https://github.com/oleksandrdubyna88/wsl_care/commit/baab38e36ad71c9566e1cde6a79d7eaa5a36f9c6))


### Bug Fixes

* **daemon:** A20 believes only the entries it asked for ([#118](https://github.com/oleksandrdubyna88/wsl_care/issues/118)) ([b76e1b2](https://github.com/oleksandrdubyna88/wsl_care/commit/b76e1b26e337c77dec5d1d09f12957766e3bf260))
* **daemon:** the disk gap advice never recommends a sparse VHD ([#115](https://github.com/oleksandrdubyna88/wsl_care/issues/115)) ([c0ef932](https://github.com/oleksandrdubyna88/wsl_care/commit/c0ef9321f7192aab4f8c84f5b939e53c8ed295e8))
* **health:** the clock verdicts say what was measured — journal.history from the reading, clock.fight's three writers, clock.jumps' stepper floor ([#136](https://github.com/oleksandrdubyna88/wsl_care/issues/136)) ([0d8a6e5](https://github.com/oleksandrdubyna88/wsl_care/commit/0d8a6e54f1eaa695adfe4af1023d1879b7e6dd31))
* **health:** the wsl-care daemon's interop scripts pin the PowerShell module path first ([#112](https://github.com/oleksandrdubyna88/wsl_care/issues/112)) ([b7c78d2](https://github.com/oleksandrdubyna88/wsl_care/commit/b7c78d20edf515c91b95109d360fadc98ecae13c))
* **privacy:** take the owner's login name out of tracked text, and find the daemon's user sentences in CI too ([#109](https://github.com/oleksandrdubyna88/wsl_care/issues/109)) ([fa7c9a3](https://github.com/oleksandrdubyna88/wsl_care/commit/fa7c9a33ed6ded406bf252c9d1835991037759ad))
* **release:** fetch-windows-daemon retries the download, bounded, timed out per attempt and logged ([#125](https://github.com/oleksandrdubyna88/wsl_care/issues/125)) ([3b9b4ff](https://github.com/oleksandrdubyna88/wsl_care/commit/3b9b4ff7eb4e840b51a1574c1d745c675deea2ea))
* **tests:** TempRoot sweeps the wsl-care-test-* roots earlier test processes left in %TEMP% ([#122](https://github.com/oleksandrdubyna88/wsl_care/issues/122)) ([dadb8dd](https://github.com/oleksandrdubyna88/wsl_care/commit/dadb8ddcc79983c4de17fa8871578c2ee9f8bfee))

## [0.4.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.3.0...daemon-v0.4.0) (2026-10-10)


### Features

* **daemon:** a timer run settles first — after a boot, and while the machine is busy ([#82](https://github.com/oleksandrdubyna88/wsl_care/issues/82)) ([912eed2](https://github.com/oleksandrdubyna88/wsl_care/commit/912eed21810f0a54b207d8e08d130757ca3b21ea))
* **daemon:** A11 on by default, with language-servers in its default families ([#75](https://github.com/oleksandrdubyna88/wsl_care/issues/75)) ([f7dbb46](https://github.com/oleksandrdubyna88/wsl_care/commit/f7dbb460ce1a8ebc5f7c9b29cdfa4bd3adc152bb))
* **daemon:** A21 ends client-gone interop relays with SIGTERM only (E14 S7b.2) ([#91](https://github.com/oleksandrdubyna88/wsl_care/issues/91)) ([9d23dc1](https://github.com/oleksandrdubyna88/wsl_care/commit/9d23dc16d82e77ae259f2604c686c2c26f8d7bbf))
* **daemon:** E10.S0 — A20's entries on stdin, the restore ceiling, none lost to the window ([#73](https://github.com/oleksandrdubyna88/wsl_care/issues/73)) ([7b1dad7](https://github.com/oleksandrdubyna88/wsl_care/commit/7b1dad73c9337b1bb7b9e5cf07c06d66ed297f10))
* **daemon:** E9 — the AI-session archive (E9.S0–E9.S5) ([#69](https://github.com/oleksandrdubyna88/wsl_care/issues/69)) ([eb498eb](https://github.com/oleksandrdubyna88/wsl_care/commit/eb498eb6571986ad42ba84edc068fb92ffffd5f9))
* **daemon:** the Windows side's MCP CPU ledger (E14 S7b.1), and the S7b plan ([#84](https://github.com/oleksandrdubyna88/wsl_care/issues/84)) ([c1e9249](https://github.com/oleksandrdubyna88/wsl_care/commit/c1e92497702eee90a5ae0ab83c69aa5381be8056))
* **extension:** E10.S1a — the archive folder, one user-layer writer, the panel's archive section ([#88](https://github.com/oleksandrdubyna88/wsl_care/issues/88)) ([6c5f148](https://github.com/oleksandrdubyna88/wsl_care/commit/6c5f148f3df096059fc756cb47901c441773ca62))
* **extension:** E10.S1b — Archive now, the daemon's A13 through the cleanup controller from a panel button ([#92](https://github.com/oleksandrdubyna88/wsl_care/issues/92)) ([7198f25](https://github.com/oleksandrdubyna88/wsl_care/commit/7198f252e556db9535c0b132096a2190afc12ba1))


### Bug Fixes

* **ci:** the Marketplace wait outlasts a 20-minute propagation and logs every attempt ([#70](https://github.com/oleksandrdubyna88/wsl_care/issues/70)) ([c002c00](https://github.com/oleksandrdubyna88/wsl_care/commit/c002c008c01b6fb5d787564c2b49f3977b707fea))
* **daemon:** a base on a network share — the mapped drive is its share, SMB's missing folder flush, the lease says why ([#80](https://github.com/oleksandrdubyna88/wsl_care/issues/80)) ([7efa0fb](https://github.com/oleksandrdubyna88/wsl_care/commit/7efa0fb83287a54a8378456dd129ca61f1b2ae55))
* **daemon:** the Windows idle rule — while Claude Code runs, a session idle for archive.windowsIdleDays may move ([#78](https://github.com/oleksandrdubyna88/wsl_care/issues/78)) ([463fc24](https://github.com/oleksandrdubyna88/wsl_care/commit/463fc2479b7299c9a3a825e0ce13d289f8450f5e))
* **daemon:** two fail-closed guards — a session on a live Claude command line stays, an Offline Files share is not trusted ([#85](https://github.com/oleksandrdubyna88/wsl_care/issues/85)) ([4499849](https://github.com/oleksandrdubyna88/wsl_care/commit/44998494325738727a5c0ea9b4a2bb13899cc00d))

## [0.3.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.2.0...daemon-v0.3.0) (2026-10-09)


### Features

* **daemon:** A19 stops idle MCP servers - a button and the timer, by pid and start (E14 S2a) ([#55](https://github.com/oleksandrdubyna88/wsl_care/issues/55)) ([bd85fd3](https://github.com/oleksandrdubyna88/wsl_care/commit/bd85fd368f91d298f812704028b82231fad07e1c))
* **daemon:** A3's timer waits until every build server is idle; language servers get their own family (E14 S3) ([#60](https://github.com/oleksandrdubyna88/wsl_care/issues/60)) ([94bbfc5](https://github.com/oleksandrdubyna88/wsl_care/commit/94bbfc50e156acc2573e6328f7479d0d3347c338))
* **daemon:** memory and swap before the evening - a report (E14 S5) ([#63](https://github.com/oleksandrdubyna88/wsl_care/issues/63)) ([9544809](https://github.com/oleksandrdubyna88/wsl_care/commit/954480969a4840f08c7d70aa456e335dcd5d0459))
* **daemon:** playwright-mcp, an interpreter-run MCP server, in the catalogue (E14 S2d) ([#61](https://github.com/oleksandrdubyna88/wsl_care/issues/61)) ([0d98c4b](https://github.com/oleksandrdubyna88/wsl_care/commit/0d98c4ba5e9451355e1c10c43eadc185de1f640d))
* **daemon:** the machine-busy signal - wsl-care busy and the pressure.cpu/io verdicts (E14 S6) ([#62](https://github.com/oleksandrdubyna88/wsl_care/issues/62)) ([513238a](https://github.com/oleksandrdubyna88/wsl_care/commit/513238a6fecfd44981c73ae3792ef2705019183f))
* **daemon:** the watch timer and A19's busy half (E14 S2b) ([#65](https://github.com/oleksandrdubyna88/wsl_care/issues/65)) ([b313ce8](https://github.com/oleksandrdubyna88/wsl_care/commit/b313ce85d96ee6e8c4d33e383a224bf2508db196))
* **daemon:** the Windows side's MCP servers, read-only, and the vmmem advice (E14 S7a) ([#64](https://github.com/oleksandrdubyna88/wsl_care/issues/64)) ([583e060](https://github.com/oleksandrdubyna88/wsl_care/commit/583e0603090400893ca65d82a23255daede7c73f))
* **daemon:** users add their own MCP programs to the watched list (E14 S2c) ([#58](https://github.com/oleksandrdubyna88/wsl_care/issues/58)) ([773522b](https://github.com/oleksandrdubyna88/wsl_care/commit/773522b230d9c0338f414aeb986d07d324fcc296))


### Bug Fixes

* **daemon:** MCP server CPU over the interval since the previous sample (E14 S1) + the twenty-sessions plan ([#48](https://github.com/oleksandrdubyna88/wsl_care/issues/48)) ([47e1d98](https://github.com/oleksandrdubyna88/wsl_care/commit/47e1d984cf13568ecb3cd67ea1872493b5546891))
* **extension:** the .vsix leak check leaves a CI service account out instead of reading it as a person ([#51](https://github.com/oleksandrdubyna88/wsl_care/issues/51)) ([36a34fc](https://github.com/oleksandrdubyna88/wsl_care/commit/36a34fc3fdc9cd36e213c65bc466ae7a4306e0c7))
* the Windows Time guard — which clock is wrong, A16 never steps to a wrong host, Start Windows Time ([#53](https://github.com/oleksandrdubyna88/wsl_care/issues/53)) ([fc8efff](https://github.com/oleksandrdubyna88/wsl_care/commit/fc8efff814cbf48b7deccc8ff13756f2c30a6d42))

## [0.2.0](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.1.2...daemon-v0.2.0) (2026-10-07)


### Features

* **daemon:** MCP server instances of the AI agents in status and every full run (E7.S2d) ([#38](https://github.com/oleksandrdubyna88/wsl_care/issues/38)) ([c5b6542](https://github.com/oleksandrdubyna88/wsl_care/commit/c5b6542d31fd882e65155f6525df501bac78ba2a))


### Bug Fixes

* **cli:** doctor's versions line is printable, the act parser neither mutates nor copies per key ([#36](https://github.com/oleksandrdubyna88/wsl_care/issues/36)) ([664e464](https://github.com/oleksandrdubyna88/wsl_care/commit/664e464ead7a607dcf667d51c4ff37d8171ea3ab))
* **daemon:** collect says it is measuring before its slow phases start ([#32](https://github.com/oleksandrdubyna88/wsl_care/issues/32)) ([8fd2ee2](https://github.com/oleksandrdubyna88/wsl_care/commit/8fd2ee279e5d1877ad7dc58541e4ce20cba59411))
* **daemon:** the PR [#10](https://github.com/oleksandrdubyna88/wsl_care/issues/10) retro round — interop on any entry, the launch instant, read errors as reasons, raw super options ([#42](https://github.com/oleksandrdubyna88/wsl_care/issues/42)) ([cb4e9ea](https://github.com/oleksandrdubyna88/wsl_care/commit/cb4e9ea2a01934581be2f8c540d13e84b914018e))
* **daemon:** the PR [#11](https://github.com/oleksandrdubyna88/wsl_care/issues/11) retro round — accepted runs wait, traces kept, derived success exits ([#43](https://github.com/oleksandrdubyna88/wsl_care/issues/43)) ([7e65e16](https://github.com/oleksandrdubyna88/wsl_care/commit/7e65e16cf16823c1af29dcb5251c6822f9263723))
* **daemon:** the PR [#16](https://github.com/oleksandrdubyna88/wsl_care/issues/16) retro round — an unknown kind is read as unknown, never guessed ([#44](https://github.com/oleksandrdubyna88/wsl_care/issues/44)) ([05ec294](https://github.com/oleksandrdubyna88/wsl_care/commit/05ec2944796e891abfccc29815d7633787f6010e))
* **daemon:** the timer runs no action while the user layer cannot be read ([#35](https://github.com/oleksandrdubyna88/wsl_care/issues/35)) ([abcdb9f](https://github.com/oleksandrdubyna88/wsl_care/commit/abcdb9f6303e9d0d4a8d16d8a85980360581456b))
* **install:** the PR [#8](https://github.com/oleksandrdubyna88/wsl_care/issues/8) retro round — purge under the run lock, wall-clock ceilings, a calendar systemd accepts for a daily timer ([#34](https://github.com/oleksandrdubyna88/wsl_care/issues/34)) ([4237537](https://github.com/oleksandrdubyna88/wsl_care/commit/4237537d12d1b128bdf5bf6bdf19891919497ed4))

## [0.1.2](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.1.1...daemon-v0.1.2) (2026-10-06)


### Bug Fixes

* **daemon:** E1 retro gate — lossy config repair turns the timer dry, protected roots' ancestors never deleted ([#26](https://github.com/oleksandrdubyna88/wsl_care/issues/26)) ([a1cf8ae](https://github.com/oleksandrdubyna88/wsl_care/commit/a1cf8aefe3d92378644d5578d86841dde47491da))
* **daemon:** the release workflow fetches the conventions checker its scenario suite reads ([54ea332](https://github.com/oleksandrdubyna88/wsl_care/commit/54ea332e16f39a50210e26a9863997d624e51c28))

## [0.1.1](https://github.com/oleksandrdubyna88/wsl_care/compare/daemon-v0.1.0...daemon-v0.1.1) (2026-10-06)


### Bug Fixes

* **daemon:** act unit's CollectMode belongs in [Unit] ([136b60d](https://github.com/oleksandrdubyna88/wsl_care/commit/136b60d30b87f5df75188e4c4c174c5525bb02da))

## 0.1.0 (2026-10-06)


### Features

* **daemon:** A1, A2 with its event, A3, A15, A16, the timer's action pass and logs / runs (E3.S3) ([220a3af](https://github.com/oleksandrdubyna88/wsl_care/commit/220a3afe8a35ebcf2725ea5127678616b3155465))
* **daemon:** Docker collectors, volume-seen.json, hygiene audit, preview --all --json and the live contract (E2.S2) ([b36b0ef](https://github.com/oleksandrdubyna88/wsl_care/commit/b36b0efbfcbf169b6b3398b0ae05954d061c43e5))
* **daemon:** E6.S0 + E6.S1 — the daemon read contract and detached runs ([#11](https://github.com/oleksandrdubyna88/wsl_care/issues/11)) ([7434800](https://github.com/oleksandrdubyna88/wsl_care/commit/7434800374163abf7ede12701525547acb2ae954))
* **daemon:** E7 daemon half — configuration trust, AI agents, A18, every number configurable ([#17](https://github.com/oleksandrdubyna88/wsl_care/issues/17)) ([4782ccf](https://github.com/oleksandrdubyna88/wsl_care/commit/4782ccf6cbac372e295125082d387b6d9b403be9))
* **daemon:** foundation seams, config layering with observe-only, config verbs (E1.S2) ([08fe810](https://github.com/oleksandrdubyna88/wsl_care/commit/08fe810bdb2d7294d4a1aa7a25b169adc20ad3de))
* **daemon:** memory, process, container and disk collectors and status --json (E2.S1) ([5d05e49](https://github.com/oleksandrdubyna88/wsl_care/commit/5d05e4947918218633ce9940fed30161a0903d82))
* **daemon:** skeleton, root build files and daemon CI (E1.S1) ([876da14](https://github.com/oleksandrdubyna88/wsl_care/commit/876da14512bfec7526fee4802842a614d9e9feef))
* **daemon:** status --json carries the threshold verdicts and the product version; golden contracts (E5.S0) ([89be8fa](https://github.com/oleksandrdubyna88/wsl_care/commit/89be8fa23f3507bb5849e89510f8c997b475f314))
* **daemon:** the action engine, the command policy and a root-only act (E3.S1) ([297c955](https://github.com/oleksandrdubyna88/wsl_care/commit/297c955a0d610553efa5227529c4fe222292830a))
* **daemon:** the full run, doctor and the container-start follower (E2.S3) ([0603b15](https://github.com/oleksandrdubyna88/wsl_care/commit/0603b15530f932032ba2a32babe484d222dee2f9))
* **daemon:** the irreversible deletions A4-A9, A11, A12, A14, A17 (E3.S2) ([1583b23](https://github.com/oleksandrdubyna88/wsl_care/commit/1583b23ac3a6edbb2c801c34f9d33b5762fbf615))
* **install:** install.sh with checksum and attestation, the three units, the empty machine layer (E4.S1) ([c72229c](https://github.com/oleksandrdubyna88/wsl_care/commit/c72229cf8fc6df7d1e2e598a5d412ee01010413b))


### Bug Fixes

* **daemon:** a full check's history line names itself by kind (§15o) ([#16](https://github.com/oleksandrdubyna88/wsl_care/issues/16)) ([b83622e](https://github.com/oleksandrdubyna88/wsl_care/commit/b83622e2e326f48350e4c60a52e2a4a0d23e5b5d))
* **daemon:** a reader never makes a run lose its history line; wall-clock runner tests run alone ([3a5febd](https://github.com/oleksandrdubyna88/wsl_care/commit/3a5febd5bfa0a59043734845e42cf035709f91fd))
* **daemon:** fail closed on unresolvable paths, revalidate the atomic write, keep stderr printable ([84b8e66](https://github.com/oleksandrdubyna88/wsl_care/commit/84b8e66d115be41ae5f8a3eab0772784d3cc7105))
* **daemon:** find powershell.exe on the mounted Windows system drive under systemd ([#10](https://github.com/oleksandrdubyna88/wsl_care/issues/10)) ([65f4360](https://github.com/oleksandrdubyna88/wsl_care/commit/65f4360475289ec4112de19ed9c628196a009299))
* **daemon:** list directories in ordinal order, and leave CI accounts out of the privacy scan ([be6b9d4](https://github.com/oleksandrdubyna88/wsl_care/commit/be6b9d4c5f232e87cb42ee5d4f55307761cea90b))
* **daemon:** start a tool by the full path found on PATH, never by the OS search ([01afc3c](https://github.com/oleksandrdubyna88/wsl_care/commit/01afc3cabd1051f4f65645948ef7792b8e9580c4))
* **daemon:** the E2 code-round findings [#0](https://github.com/oleksandrdubyna88/wsl_care/issues/0)-[#11](https://github.com/oleksandrdubyna88/wsl_care/issues/11) (gate session 714367be) ([e135f82](https://github.com/oleksandrdubyna88/wsl_care/commit/e135f823f9cbd4f4db8129444faddbbf87f238b3))
* **daemon:** the E3 gate code round (session a90e342d) — findings [#0](https://github.com/oleksandrdubyna88/wsl_care/issues/0)-[#4](https://github.com/oleksandrdubyna88/wsl_care/issues/4), [#6](https://github.com/oleksandrdubyna88/wsl_care/issues/6)-[#11](https://github.com/oleksandrdubyna88/wsl_care/issues/11) ([33fee61](https://github.com/oleksandrdubyna88/wsl_care/commit/33fee61a216272e122c73a1f6c50c88695256bb4))
* **daemon:** the E3 independent review — anonymous by label, failed deletions counted, safe re-checks ([7b371bb](https://github.com/oleksandrdubyna88/wsl_care/commit/7b371bb2247fa6ae76f560de0599c5eaac20b206))
* **daemon:** the timer says so with --timer; INVOCATION_ID is never read ([9dce137](https://github.com/oleksandrdubyna88/wsl_care/commit/9dce1379f274804fc7f5e425b71b62e6a0e0d455))
* **extension:** the E5 code round — a signing job of its own, the minimum daemon as an artefact, safe re-runs, and five client fixes ([b21aa77](https://github.com/oleksandrdubyna88/wsl_care/commit/b21aa77aa6df3eea984063221502744cc28eb611))
* **install:** pin the attestation to release.yml at the tag, verified by root from a bundle ([cb8324a](https://github.com/oleksandrdubyna88/wsl_care/commit/cb8324a076b08bfe5fa06f3812b7fa6a672f7e42))
* **install:** repeat the pinned tag and version in every re-run line, the skip line a loud last resort ([7ea976a](https://github.com/oleksandrdubyna88/wsl_care/commit/7ea976a96b6b849ed0ade9114404ecb75b4f70a7))
* **release:** native archive path, Windows packaging on every pull request, honest release-please config ([54739aa](https://github.com/oleksandrdubyna88/wsl_care/commit/54739aaa1aad020dbb8eb5724b6a77f268913f8b))
