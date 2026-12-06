# Third-party notices

DuckNote is released under the MIT License (see [LICENSE](LICENSE)). It also
contains, or is derived from, the works below; their notices are reproduced
here as their licenses ask.

## Vantage — the look of the network map

The map's cards, front panels, cables, legend and colours follow Vantage
(https://github.com/levi-xy/vantage); some drawing shapes and sizes are taken
from it.

```
MIT License

Copyright (c) 2026 levi-xy

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## oui-data — the registry of network-card makers

`src/DuckNote.Scan/Resources/oui-ieee.txt.gz` is made from the oui-data package
(https://github.com/silverwind/oui-data), the IEEE OUI registry as JSON, with
the vendor names shortened.

```
BSD 2-Clause License

Copyright (c) silverwind
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR
ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
(INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## NetBird — the NetBird logo on VPN links

The NetBird logo drawn on VPN links comes from the NetBird repository
(https://github.com/netbirdio/netbird, `client/ui/frontend/src/assets/logos/netbird.svg`).

```
BSD 3-Clause License

Copyright (c) 2022-2026 NetBird GmbH & AUTHORS

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## Simple Icons — the logos of VPN services, systems, platforms and makers

These logos come from Simple Icons (https://simpleicons.org), released under
CC0 1.0:

- on VPN links: Tailscale, NordVPN, ZeroTier, Cloudflare, WireGuard and OpenVPN;
- on virtualizers and their links: Proxmox, VMware, Docker, Kubernetes, QEMU,
  VirtualBox, Nutanix, Linux Containers, Podman and TrueNAS;
- on computers, phones and servers: Apple, Android, Linux, Ubuntu, Debian,
  Raspberry Pi and FreeBSD;
- before the model of network devices, NAS, UPSes and printers: HP, Keenetic,
  Ubiquiti, MikroTik, Fortinet, Juniper Networks, Palo Alto Networks,
  SonicWall, OPNsense, pfSense, OpenWrt, Linksys, Cisco, NETGEAR, TP-Link,
  Huawei, ASUS, AVM FRITZ!, Xiaomi, Synology, QNAP, TrueNAS, Unraid, NetApp,
  Dell, Lenovo, Fujitsu, Supermicro, NVIDIA, Schneider Electric, Epson and
  Kyocera.

The makers whose logo is not in Simple Icons (Aruba, HPE, Cisco Meraki, Zyxel,
Sophos, D-Link, Eaton, APC and the others in
`src/DuckNote.Notes/Web/src/map/vendors.js`) are written as their name, in
their colour.

## Trademarks

The names and logos of the VPN services, systems, platforms and device makers
belong to their owners. DuckNote uses them only to show at a glance which
service a link uses or what a device is; it is not affiliated with or endorsed
by any of them.
