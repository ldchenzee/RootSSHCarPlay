#pragma once

// Restore the four QtCar video-while-driving function prologues. Returns 0
// when QtCar is not running, already restored, or successfully restored.
int rootd_video_restore(void);
