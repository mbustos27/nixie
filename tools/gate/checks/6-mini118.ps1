# The basics gate (Nixie 1.18): the mini player. Dot-sources the stream's script (every way in and out, both input orders; the video
# plays on in a small always-on-top window; the full bars give way to the mini bar and come back; Close and a page leave put the
# window back). One theme per job (NIXIE_LAYOUT). Optional env: MINI_SIZE=1280x720.
. (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-118-mini.ps1')
