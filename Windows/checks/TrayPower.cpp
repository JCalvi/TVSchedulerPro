#include "../TrayTime.h"
#include "../TrayPower.h"
#include <cassert>
#include <cstdio>
int main(){
    using P=TrayPower;
    P p;
    assert(TrayTime::recording(0)==L"0 min");
    assert(TrayTime::recording(60)==L"60 min");
    assert(TrayTime::recording(61)==L"1h 1m");
    assert(TrayTime::recording(1439)==L"23h 59m");
    assert(TrayTime::recording(1440)==L"1d 0h 0m");
    assert(TrayTime::recording(6987)==L"4d 20h 27m");
    assert(TrayTime::recording(10079)==L"6d 23h 59m");
    assert(TrayTime::power(0)==L"0s");
    assert(TrayTime::power(59)==L"59s");
    assert(TrayTime::power(60)==L"1m 0s");
    assert(TrayTime::power(899)==L"14m 59s");
    assert(TrayTime::power(900)==L"15m 0s");
    assert(!P::protectedCapture(0,-1) && !P::protectedCapture(0,11));
    assert(P::protectedCapture(0,10) && P::protectedCapture(6,-1));
    assert(p.update(0,0,0,-1,true,false)==P::Disabled);
    for(int mode=3;mode<=4;++mode){
        assert(p.update(0,mode,0,-1,true,false,true)==P::Playback);
        assert(p.update(1000,mode,0,-1,true,false)==P::Counting && p.remaining==900);
        assert(p.update(1900,mode,0,-1,true,false)==P::Warn);
        assert(p.update(1910,mode,0,-1,true,false,true)==P::Playback);
        assert(p.update(4000,mode,0,-1,true,false,true)==P::Playback);
        assert(p.update(4001,mode,0,-1,true,false)==P::Counting && p.remaining==900);
        p.reset();
        auto tick=[&](int t){return p.update(t,mode,0,11,true,false);};
        assert(tick(0)==P::Counting && p.remaining==900);
        assert(tick(899)==P::Counting && p.remaining==1);
        assert(tick(900)==P::Warn && p.remaining==10);
        assert(p.update(910,mode,1,-1,true,false)==P::Recording);
        assert(tick(911)==P::Counting && p.remaining==900);
        assert(tick(2000)==P::Warn && p.remaining==10);
        assert(p.update(2010,mode,0,10,true,false)==P::Recording);
        assert(p.update(2011,mode,0,-1,false,false)==P::WrongPlan);
        assert(p.update(2012,mode,0,-1,true,true)==P::OtherRecorder);
        assert(p.update(2013,mode,-1,-1,true,false)==P::Offline);
        assert(tick(2014)==P::Counting);
        assert(tick(2914)==P::Warn);
        p.reset(); // keep working or resume
        assert(tick(2924)==P::Counting && p.remaining==900);
        assert(tick(3824)==P::Warn);
        assert(tick(3833)==P::Warn && p.remaining==1);
        assert(tick(3834)==P::Suspend);
        p.reset();
    }
    puts("Tray sleep policy tests passed");
}
