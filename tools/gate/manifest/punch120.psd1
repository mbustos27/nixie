# The basics gate (Nixie 1.20, hole punching): Settings > Other devices > Direct link (advanced) is off on a new install and says in one plain line that a
# STUN server sees this PC's IP; Test my connection cannot be pressed while it is off; turned on, the list holds the two default servers, the test says
# a plain result and turning the switch off clears it; the invite screen offers a direct invite only while the switch is on, makes one with no address
# typed, refuses a wrong answer in words, and Leave and Esc are the ways out. The list is set to a TEST-NET address, so no real STUN server is asked.
@{
    Checks = @(
        @{
            Id       = 'punch120-direct-link'
            Class    = 4
            Owner    = 'punch120'
            What     = 'Settings has the Direct link switch, off, with the line that a STUN server sees the IP, and Test my connection disabled while off; turned on the list holds the two default servers and the test says in plain words what it found, which the switch off clears; the invite screen offers Make a direct invite only while on, makes an invite with an answer box, refuses a wrong answer in words, Leave ends it and Esc closes the screen'
            Kind     = 'then'
            Then     = 'tools\ui-harness\offscreen\then-120-punch.ps1'
            Steps    = 'home'
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 8
            Fails173 = 'new in 1.20 (hole punching): no build before it has the Direct link card or the direct invite'
        }
    )
}
