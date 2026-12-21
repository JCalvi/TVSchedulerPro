#pragma once
#include <cstdint>

// Times are monotonic seconds. Never count time across a suspend or a lost service.
struct TrayPower {
    enum Phase { Disabled, Offline, Recording, Playback, OtherRecorder, WrongPlan, Counting, Warn, Suspend };
    static constexpr int interval=900, warning=10;
    Phase phase=Disabled;
    std::uint64_t deadline=0;
    int remaining=0;
    static bool protectedCapture(int active,int minutes) {
        return active>0 || (active==0 && minutes>=0 && minutes<=10);
    }
    void reset() { deadline=0; remaining=0; phase=Disabled; }
    Phase update(std::uint64_t now,int mode,int active,int minutes,bool tvsp,bool other,bool playing=false) {
        if(!mode || active<0 || protectedCapture(active,minutes) || playing || other || !tvsp) {
            reset();
            return phase=!mode?Disabled:active<0?Offline:protectedCapture(active,minutes)?Recording:
                playing?Playback:other?OtherRecorder:WrongPlan;
        }
        if(phase!=Warn && !deadline)deadline=now+interval;
        if(phase!=Warn && now<deadline){
            remaining=static_cast<int>(deadline-now);
            return phase=Counting;
        }
        // A stalled desktop must still show the entire warning.
        if(phase!=Warn)deadline=now+warning;
        if(now>=deadline){reset();return phase=Suspend;}
        remaining=static_cast<int>(deadline-now);
        return phase=Warn;
    }
};
