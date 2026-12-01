#!/bin/bash
cd /d/PROJECT/ALKAROS/src/Clients/PosTerminal
NODE_OPTIONS=--max-old-space-size=1024 timeout 170 npx vitest run --pool=forks --maxWorkers=1 "$@"
