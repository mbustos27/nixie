# The basics gate (Nixie 1.21): the mini player's size. T and the bar's button step through Small/Medium/Large, Ctrl+Plus/Minus and the
# wheel step by tenths, a scripted drag keeps 16:9 with the frame times measured, the size is kept across Esc and P, and nothing else
# changes it. One theme per job (NIXIE_LAYOUT). Optional env: MINISIZE_CHOICE=Small|Medium|Large (set the same in Settings).
. (Join-Path $PSScriptRoot '..\..\ui-harness\offscreen\then-minisize.ps1')
