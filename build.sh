#!/bin/bash
# build.sh   Builds bin/CanoeSnes9x.exe (needs mono-mcs and the 4.5 reference assemblies of mono-devel). It runs on Windows with
# .NET Framework 4.5 or newer, i.e. every Windows 8 to 11, and under mono. The reference assemblies matter: mono's own mscorlib
# holds types that Windows has in System.dll and System.Core.dll, an exe built against it does not start there.
cd "$(dirname "$0")" && mkdir -p bin && A=${NETREF:-/usr/lib/mono/4.5-api} && mcs -noconfig -nostdlib -optimize+ -warn:4 -target:winexe -platform:anycpu -out:bin/CanoeSnes9x.exe \
 $([ -f res/app.ico ] && echo -win32icon:res/app.ico) $(for r in mscorlib System System.Core System.Drawing System.Windows.Forms System.IO.Compression; do echo "-r:$A/$r.dll"; done) \
 -resource:res/canoe_layout.txt,canoe_layout.txt -resource:res/canoe_base.txt,canoe_base.txt -resource:res/snes9x_fields.tsv,snes9x_fields.tsv $([ -f src/Dev.cs ] && echo -define:DEV) src/*.cs
