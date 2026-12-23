# The basics gate (Nixie 1.21, friend inbox): off until turned on; a nixie:// link asks "Add Robin?" with the key in the Nixie that runs, and Enter is the
# no; a friend's suggestion comes to Home by itself; Friends has the link and answers who asks; a suggestion goes out; a friend's watch invite has Join and
# Not now (1.23) and is not joined; off again. A relay on this PC and two friends played by a Core test (needs Node, npm ci in tools\friend-inbox, and the Core tests built).
@{
    Checks = @(
        @{
            Id       = 'inbox121'
            Class    = 4
            Owner    = 'inbox121'
            What     = 'The friend inbox is off until turned on; a nixie:// link asks to add the friend, with their key, in the Nixie that runs; a suggestion comes to Home and one goes out; Friends answers who asks; a watch invite that names a typed address gets no Join card, is filled in under Connect another way with a line above Join that says where it connects and who sees this PC''s IP address, and is not joined'
            Kind     = 'script'
            Script   = 'tools\ui-harness\inbox\run.ps1'
            Themes   = 'all'
            Sizes    = 'none'
            Dev      = $true
            Minutes  = 5
            Fails173 = 'new in 1.21 (friend inbox): no build before it has the switch, the link or the question'
        }
    )
}
