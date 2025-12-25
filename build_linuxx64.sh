#!/bin/bash
find src -maxdepth 2 -mindepth 2 -type d \( -name "bin" -o -name "obj" \) -exec rm -rf {} \;

dotnet publish src/NtStreamer.App -r linux-x64 -c Release -o dist_linux64 --self-contained true /p:PublishTrimmed=true -p:TrimMode=partial /p:DebugType=None /p:DebugSymbols=false /p:PublishSingleFile=true