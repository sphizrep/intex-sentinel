# InteX Sentinel

[Italiano](README.md) · **English**

A desktop app for Windows 11 that shows who your PC is talking to, alerts you when a program connects to an address known
to be malicious, and lets you block it. It also keeps an eye on your home network and on the PC itself: resources, disks,
temperatures and startup programs.

It runs in the background with an icon in the notification area. Your data stays on the PC: no account, no telemetry. The app
goes online only for the things you ask for, and to see whether there's a new version, a check you can turn off
([full list](#internet-connections)).

It's available in English and Italian: the first time, it follows the language of Windows, and you can change it in
*Settings › General › Language*.

## What it does

| Section | What's in it |
|---|---|
| **My page** | Pages of your own, with the cards you choose: charts, values, pings, summaries of the other sections |
| **Network** | Overview with the map of destinations; live Connections, as a table and as charts; Protection (reviewed destinations, lists, firewall and thresholds, programs and data limits); traffic History |
| **Home network** | Connected Devices; Sentinel and router (suspicious changes, Internet connection, public IP, open ports); wired or Wi-Fi Link |
| **System** | Overview; Resources, processor and GPU; Processes; Disks (health and space, clean-up, map of disks and partitions); Startup and services; Sensors; History |
| **Tools** | Ping and route; Ports; Throughput between two PCs at home and Internet speed; RiR, BGP and DNS; Test log |

At the top right you'll find the protection status, **Alerts** and **Settings**. You can hide the sections you don't need:
protection carries on regardless. Tutorials and glossary are in *Settings › Guide and glossary*.

You arrange pages with the **Customise** button (Ctrl+E): pick up a card and drag it where you want it (near the edge, the page
scrolls by itself), change its width and height from its borders, or hide it with the × on the tab that carries its name, above
the card. Outside “Customise” the page stays put. In the two Overviews cards can only be hidden, and in Link the signal ring
and its values always stay at the top. Whatever you change is still there next time: page layout, table columns, sorting and
filters, chart styles, periods. In *Settings › General* you can save all your choices to a file, for example to take them to
another PC, and put the pages back as they were when first installed.

## Installing

1. Download `InteXSentinel-Setup-<version>.exe` from the **Releases** page of this repository and open it.
2. Windows asks for administrator permission once. The app is meant for whoever is signed in to Windows, even if the
   administrator password belongs to another account: the last page of the installer shows their name.
3. At first start, the guide offers to download the lists and databases. Until you do, no address can turn out to be
   blacklisted.

The installer is signed with a personal certificate that Windows doesn't recognise: you may see a warning and, if Smart App
Control is on, Windows may block it.

Installing copies the program to `C:\Program Files\IntExtMonitor`, creates the `IntExtMonitor` Windows service and starts the
app every time you sign in. It doesn't create any firewall rules. The sensor driver is optional and off by default
([Sensors](#sensors)).

To remove everything, including the firewall rules created by the app: *Windows Settings › Apps › Installed apps*.

## Alerts and blocking

The first time something connects to a blacklisted destination, you get a Windows notification with the program, the address,
the list that reports it, and the **Block** and **Allow** buttons. Your decision goes to *Network › Protection › Reviewed
destinations*: that destination won't alert you again, and you can change your mind at any time. If you unblock a blocked
destination, the alert may come back.

**Block** creates two rules in Windows Firewall, `IntExtMonitor – Blocca <IP>`, one outbound and one inbound, and closes any
IPv4 TCP connections already open. (Rule names stay in Italian whatever the language, because the app finds its own rules by
name.) **Allow** and **Unblock** remove only those two rules: other rules are never touched. Local and reserved addresses can't
be blocked from here.

If another firewall, such as an antivirus one, has taken over from Windows Firewall, each rule also has a matching Windows
Filtering Platform filter. Filters are removed when you unblock or when the service stops, and created again when it starts.

Besides single destinations, you can:

- block a whole program, outbound, inbound or both ways;
- give a program, or the whole PC, a data limit per day, week or month, with an alert at 80% and when it's exceeded and, if you
  choose so, the program blocked until the end of the period;
- get an alert when traffic stays above a threshold, when a program never seen before uses the network, or when a known one
  changes its signature or its contents.

Attempts to reach blocked destinations are counted, with program and time.

### The lists

| List | Type | Contents |
|---|---|---|
| [abuse.ch Feodo Tracker](https://feodotracker.abuse.ch) | IP | command servers of banking botnets |
| [Spamhaus DROP](https://www.spamhaus.org) | IP | networks hijacked or run by criminals |
| [FireHOL level1](https://github.com/firehol/blocklist-ipsets) | IP | a cautious mix of several lists |
| Emerging Threats compromised | IP | compromised machines attacking other systems (medium reliability) |
| [HaGeZi TIF mini](https://github.com/hagezi/dns-blocklists) | domains | malware, phishing and command servers |

Lists are downloaded **only** when you press the button; after 7 days the page reminds you that they're old. If a download
fails, the previous copy stays in use. A list is rejected if it covers more than 2% of the Internet or if it has changed more
than fivefold; a large change that stays the same for 3 days is accepted.

You can add IP addresses, prefixes and domains by hand, or import them from a text or CSV file. A domain also covers its
subdomains. Private and reserved addresses are never checked.

For each list you choose what happens:

| Choice | Effect |
|---|---|
| Off | the list is neither downloaded nor checked |
| Note only | the connection shows the list, with no alert |
| **Alert** (default) | notification with Block and Allow |
| Automatic blocking | blocks at the first connection and tells you afterwards |

**Preventive blocking**, off by default, creates the rules for every address on a list in advance. For domain lists, it blocks
the addresses as soon as the DNS answer arrives: the first packets may get through.

Limits of automatic and preventive blocking:

- a destination you've allowed is never blocked automatically;
- **essential services** (the router and DNS in use, Windows updates, antivirus, browsers and others listed in
  [`EssentialServices.cs`](src/IntExt.Core/Blacklists/EssentialServices.cs)) aren't blocked automatically: you get an alert;
- a domain can keep at most 8 addresses blocked, and blocks that come from a domain expire after 7 days unless you confirm them;
- the firewall blocks addresses, not names: blocking a domain also blocks the other sites hosted at the same address.

After every download with new contents, the service goes back over the history and points out destinations contacted in the past
that are now on a list.

## Home network

The PC passively reads its table of neighbouring devices. Active scanning and queries for device names only start on networks
you confirm as “home”: in the office, in a hotel or on public Wi-Fi they never start.

Alerts cover new devices, a router that changes identity, two devices with the same address, a change of DNS or DHCP, a new port
open to the Internet, and Wi-Fi networks that are open or whose security has been weakened. The router is queried over UPnP,
read-only.

To show the name, channel and security of the Wi-Fi network, recent versions of Windows 11 require the *Location* permission:
the app explains this and asks for it only when you press the button.

The Wi-Fi signal percentage is worked out by the app from the measured dBm, always shown next to it: 100% from −45 dBm up, 80%
at −55, 60% at −67, 40% at −75, 20% at −82, 0% at −90, in a straight line between one point and the next. It's stricter than the
Windows one, which can still show a high value with a weak signal; the Windows figure is in the tooltip of the signal ring.

## Internet speed

*Tools › Throughput › Internet* measures the download, upload and ping of your connection, idle and at full load, with eight
connections at once to a public test server (iperf3). It only runs when you press **Start**, never by itself. Before each test,
the page tells you who receives the PC's IP address: there are three servers, fixed in the app, run by well-known operators who
publish them on their own websites. If the first is busy, the next one is used.

During the test a speedometer follows the speed; at the end it shows the average download and upload. The scale is always the
same, from 0 to 10 Gbit/s and wider at the low end, so you can compare two tests at a glance.

Below the test status are the name and IP address of the server used; one click copies the address.

Next to the result is what may have limited it: cable or Wi-Fi, VPN, traffic from other programs. In practice a 1 Gbit/s cable
reaches about 940 Mbit/s, even on a faster connection. Results stay on the PC for 90 days; the latest is also shown in *Home
network › Link*.

## Sensors

Temperatures, fans and power are read with
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor). GPU and disks work without a driver. CPU,
motherboard and fans need the signed [PawnIO](https://pawnio.eu) driver: the installer offers it with a box that's unticked by
default, and you can remove it from *Installed apps*.

For the processor, the readings that count are *Core Average*, *Core Max* and *CPU Package*, where available: summaries, the
highest temperature and alerts are based on these. *Distance to TjMax* values say how many degrees are left before the
processor's limit: they're in the list, marked as headroom, but don't count as temperatures. For a disk that reports a *Composite
Temperature*, that's the one that counts, the same one the disk's own limits refer to: numbered sensors (*Temperature #1*,
*#2*), which often measure the controller, are in the list and can be added to the chart, but don't trigger alerts.

An alert is raised when a sensor stays above its threshold for the time chosen in *Sensors › Thresholds and alerts*. While it
stays above, the System Overview shows the affected component in red, and only that one; the red goes away when the value comes
back down or the threshold is raised, while alerts already raised stay in the alert centre. Disk temperature has a single
threshold, shared by *Disks* and *Sensors*: change it on one page and it changes on the other. Alert durations and pauses are
timed with the system's stopwatch, so correcting the PC's clock doesn't affect them.

## Disk map

The tab carries a **Beta** badge: it's still in development and may change.

*System › Disks › Map* shows each disk as a core with its partitions attached, including hidden ones (boot, reserved, recovery)
and unallocated space. Disks are compared with each other by capacity, and volumes with volumes: a volume is never drawn larger
than a disk, even if it holds more. After **Analyse**, the same analysis as in *Health and space*, opening a volume shows its
folders as smaller spheres.

You can arrange the spheres as you like and give each one labels with their own text and colour. Positions and labels stay on
the PC and aren't included in the exported settings file, because they're tied to the disks' serial numbers. A USB stick that
comes back gets its own again if it has a serial number; if it doesn't, the app recognises it by its volume code, which changes
when the stick is formatted.

The map sits on the page background, without a card, and comes in four styles, chosen in **Customise** with *Map style*:
**Spheres**, **Rings** (thin circles, with an arc showing how full the volume is), **Crystals** (hexagons) and **Tiles**. The
first three are the same drawing, with the same positions. In Tiles each disk is a rectangle divided between partitions and
folders in proportion to their space: positions are fixed and nothing can be dragged.

For a volume with a letter or a folder, the details panel has **File Explorer**, which opens the folder in Windows, and
**Copy path**. The map shows folders only, each with its size and number of files; files aren't spheres. A folder's panel says
how many folders and files sit directly in it, and the **Files** button opens the list, largest first (up to two hundred): the
dashboard reads the folder at that moment, names and sizes only. For a volume, after the analysis, the panel also lists its
five largest files. From each file you can open File Explorer with the file already selected, or copy its path. These actions
run as the person using the PC, without administrator rights; InteX doesn't open files.

From the same panel you can create a **New folder** inside the selected one, and **Rename** or **Delete** a folder or one of
the listed files. Delete always asks for confirmation in the panel and moves the item to the Windows Recycle Bin; on USB
sticks, cards and network folders, which have no Recycle Bin, it deletes permanently and says so first. The map removes the
sphere straight away; the sizes of the folders around it are updated by the next analysis. **Move** lets you pick the destination folder in the
Windows dialog and asks for confirmation in the panel; if something with the same name is already there nothing is moved,
and towards another disk Windows does the copying, with its own progress window. From inside a volume a folder can also be dragged (from further out, grabbing it moves its volume): onto a volume
or folder that can take it, which lights up, and letting go brings up the same confirmation; dropped on empty space it stays
where you put it on the map, and no files are touched. The dashboard does this too as the person using the PC, never the service: nothing is overwritten and nothing goes
through links to other folders. Windows, the program folders, ProgramData, the system folders at the top of each volume (the
Recycle Bin, *System Volume Information* and so on), other users' profiles, AppData and InteX's own folders stay view-only;
the users folder, your own profile and its known folders (Desktop, Documents and so on) can't be renamed. A new folder
appears on the map straight away, already selected; empty folders have their own small sphere too.

The map is for looking only: InteX doesn't create, format or resize partitions. For that, a button opens Windows *Disk
Management*.

## Security and privacy

### Two parts, separate permissions

A single executable, `IntExtMonitor.exe`, works in two ways:

| Part | Permissions | What it does |
|---|---|---|
| **Service** | LocalSystem | connections, bytes, lists, firewall, sensors, histories |
| **App** | standard user | icon, notifications, dashboard, home network, tools |

They talk over a named pipe reserved for the user who installed the app. The service only accepts commands from the installed,
signed `IntExtMonitor.exe`, and refuses connections from the network. The app in turn checks that it's talking to the real
service.

### Confirming with your Windows PIN

These actions ask for your Windows PIN, fingerprint or face every time:

- allowing or unblocking an address, even if no list reports it yet;
- turning a list off, choosing a weaker behaviour for it or removing its preventive blocking;
- stopping, restarting or disabling a Windows service;
- **Exit**, which closes the app and turns monitoring off.

Only Windows sees the PIN: the service checks a signature tied to that action. The first time, and after the PIN has been
reset, administrator approval is needed too; if the registered PIN changes, you get a notification. Without Windows Hello,
administrator approval is enough, every time.

Another PIN, optional and belonging to the app, protects the opening of the dashboard (*Settings › PIN*).

### Action log

*Alerts › Action log* lists what has been done with the service's permissions: when, who decided it, on what and with what
outcome, including refused confirmations and the PIN being registered or changed. The app can only read it. It goes back one year,
up to 20,000 rows. Anyone who is an administrator of the PC can still edit the file or stop the service.

### Internet connections

Only two things start by themselves: the check for a new version, until you turn it off, and repeated ping, if you turn it on.

| When | To |
|---|---|
| You update the lists | the websites of the lists in the table above |
| You update the network database (ASN) | iptoasn.com and the five regional registries (RIPE, ARIN, APNIC, LACNIC, AFRINIC) |
| You update the geographic database | db-ip.com |
| You search in *RiR, BGP and DNS* | RIPE Stat and the registries' RDAP servers, which receive what you searched for; the PC's DNS for names |
| You press *Start* in *Throughput › Internet* | a public test server, whose operator receives the PC's IP address: Init7 (`speedtest.init7.net`), Scaleway (`ping.online.net`) or Leaseweb (`speedtest.fra1.de.leaseweb.net`), the one you chose or the first available |
| You press *Read public IP* | Cloudflare (`1.1.1.1`) |
| The service starts, once a day after that, or you press *Check for updates…* | GitHub, the list of versions in this repository, which receives the PC's IP address and the installed version |
| You press *Download and install* | GitHub, the installer of the new version |
| You press *Check on VirusTotal* | the browser opens the page of the SHA-256 hash; the file isn't uploaded |
| You run a ping or traceroute | the destination you choose |

### Updates

Every time the service starts, and once a day after that while the app is running, it checks whether this repository has a new
version. If it does, you get a notification, and a
card appears at the bottom right of the dashboard and stays there until you install it. Both offer **Update…**, **Later** (the
notice comes back at the next check) and **Skip this version** (it only comes back with a later one). Opening the dashboard
doesn't start a check. With Windows Fast Startup, shutting the PC down and turning it on again doesn't restart the service:
the daily check covers that. The app downloads nothing by itself and says nothing when there's no network. The check begins after the
first-start guide and can be turned off in *Settings › Updates › Notice at startup*.

**Update…** and *Settings › Updates › Check for updates…* open the same window, which only accepts installers published in this
repository. It checks their SHA-256 hash and signature, then the service checks them again in a folder only administrators can
write to, and only then does the installation start. No credentials are needed. Settings, decisions and histories are kept.

To report a security problem: [SECURITY.en.md](SECURITY.en.md).

### Where the data is

| Folder | Contents | Who can read it |
|---|---|---|
| `%ProgramData%\IntExtMonitor` | decisions, lists, data limits, known programs, histories, action log | administrators |
| `%LOCALAPPDATA%\IntExtMonitor` | settings, alerts, home network, Wi-Fi, router, network tests, ASN and geographic databases, `crash.log` | your user |

Traffic and resource histories are kept for 90 days by default; you can change this in the app.

When an update changes the format of the settings, a copy of how they were before is kept next to `settings.json`
(`settings.backup-v<number>.json`).

## Limits to be aware of

- Site names come from the answers of the Windows DNS: browsers with their own encrypted DNS may not show up, and a program
  already on the PC can forge them.
- Bytes per connection are counted from when the service starts.
- Power in watts is an estimate on the low side: it only adds up what the components report.
- The location and country of destinations are approximate.

## Development

You need the [.NET 10](https://dotnet.microsoft.com/download/dotnet/10.0) SDK. The code also builds on Linux; the app only runs
on Windows.

```powershell
dotnet build -c Release
dotnet test -c Release
dotnet run --project src/IntExt.App                   # user app
dotnet run --project src/IntExt.App -- --service      # service in a console, as administrator (Ctrl+C to stop it)
```

```
src/IntExt.Core            logic without Windows: lists, alerts, histories, rules, messages between app and service
src/IntExt.Core/Texts      the app's texts, one folder per language
src/IntExt.Windows         Windows APIs: connections, ETW, firewall, disks, signature
src/IntExt.Service         service
src/IntExt.App             WPF app and entry point of the executable
tests/IntExt.Core.Tests    tests that run anywhere
tests/IntExt.Windows.Tests tests that need Windows
installer, scripts         Inno Setup installer, manual installation, regenerating icons, map and vendor list
```

Bytes per connection come from ETW (Event Tracing for Windows), without a driver.

The build on GitHub compiles and tests every change. When the version in `Directory.Build.props` changes on `main`, and the owner
approves, it builds, signs and publishes the installer.

The internal name is still `IntExtMonitor` (service, folders, firewall rules), so that updates find the data and blocks of earlier
versions.

## Using the code

You can install and use the app free of charge; to reuse the code, ask the author. The third-party components listed below keep
their own licences.

## Credits and third-party licences

- Address locations: [IP Geolocation by DB-IP](https://db-ip.com), CC BY 4.0
- Map: [Natural Earth](https://www.naturalearthdata.com), public domain
- Libraries and drivers: [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)
