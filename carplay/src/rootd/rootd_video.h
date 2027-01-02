#pragma once

// Restore the twelve QtCar theater/fullscreen patch sites. Returns 0 when
// QtCar is not running, already restored, or successfully restored.
int rootd_video_restore(void);
