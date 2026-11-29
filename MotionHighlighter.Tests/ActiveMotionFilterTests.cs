using MotionHighlighter;
using OpenCvSharp;

namespace MotionHighlighter.Tests
{
    /// <summary>
    /// Verifies that <see cref="ActiveMotionFilter"/> isolates actively moving objects
    /// and prevents lingering red background-adaptation trails from producing green bounding boxes.
    /// </summary>
    [TestClass]
    public class ActiveMotionFilterTests
    {
        [TestMethod]
        public void BuildActiveMotionMask_RejectsLingeringRedTrailAndVacatedGhost_KeepsCurrentObject()
        {
            const int width = 320;
            const int height = 240;

            // Simulate a dark scene (intensity 40) with a bright moving square (intensity 220)
            // moving right: t-2 at x=40, t-1 at x=100, t at x=160.
            using Mat framePrevPrev = new Mat(height, width, MatType.CV_8UC1, new Scalar(40));
            using Mat framePrev = new Mat(height, width, MatType.CV_8UC1, new Scalar(40));
            using Mat frameCurr = new Mat(height, width, MatType.CV_8UC1, new Scalar(40));
            using Mat bgGray = new Mat(height, width, MatType.CV_8UC1, new Scalar(40));

            Rect posPrevPrev = new Rect(40, 80, 40, 40);
            Rect posPrev = new Rect(100, 80, 40, 40);
            Rect posCurr = new Rect(160, 80, 40, 40);

            Cv2.Rectangle(framePrevPrev, posPrevPrev, new Scalar(220), -1);
            Cv2.Rectangle(framePrev, posPrev, new Scalar(220), -1);
            Cv2.Rectangle(frameCurr, posCurr, new Scalar(220), -1);

            // Background model absorbed faint ghosts at the previous positions (causing red highlights there)
            Cv2.Rectangle(bgGray, posPrevPrev, new Scalar(85), -1);
            Cv2.Rectangle(bgGray, posPrev, new Scalar(85), -1);

            // Foreground mask (red overlay) has BOTH the red trails and the current moving object
            using Mat binaryForeground = new Mat(height, width, MatType.CV_8UC1, new Scalar(0));
            Cv2.Rectangle(binaryForeground, posPrevPrev, new Scalar(255), -1);
            Cv2.Rectangle(binaryForeground, posPrev, new Scalar(255), -1);
            Cv2.Rectangle(binaryForeground, posCurr, new Scalar(255), -1);

            using Mat activeMask = ActiveMotionFilter.BuildActiveMotionMask(
                binaryForeground,
                frameCurr,
                framePrev,
                framePrevPrev,
                bgGray,
                motionThreshold: 25,
                filterTrails: true);

            // Verify zero pixels remain in the lingering red trail (t-2) and vacated ghost (t-1)
            using Mat trailRoi = new Mat(activeMask, posPrevPrev);
            using Mat vacatedRoi = new Mat(activeMask, posPrev);
            using Mat currentRoi = new Mat(activeMask, posCurr);

            Assert.AreEqual(0, Cv2.CountNonZero(trailRoi), "Lingering red trail from t-2 must not produce active box pixels.");
            Assert.AreEqual(0, Cv2.CountNonZero(vacatedRoi), "Vacated ghost from t-1 must not produce active box pixels.");
            Assert.IsTrue(Cv2.CountNonZero(currentRoi) > 1000, "Actively moving object at current position must be preserved.");
        }

        [TestMethod]
        public void BuildActiveMotionMask_IgnoresCompressionNoiseOverStaticRedTrail()
        {
            const int width = 320;
            const int height = 240;

            using Mat framePrevPrev = new Mat(height, width, MatType.CV_8UC1, new Scalar(50));
            using Mat framePrev = new Mat(height, width, MatType.CV_8UC1, new Scalar(50));
            using Mat frameCurr = new Mat(height, width, MatType.CV_8UC1, new Scalar(50));
            using Mat bgGray = new Mat(height, width, MatType.CV_8UC1, new Scalar(50));

            // Static red trail region where background model still differs from current frame
            Rect redTrail = new Rect(80, 60, 100, 100);
            Cv2.Rectangle(bgGray, redTrail, new Scalar(100), -1);

            using Mat binaryForeground = new Mat(height, width, MatType.CV_8UC1, new Scalar(0));
            Cv2.Rectangle(binaryForeground, redTrail, new Scalar(255), -1);

            // Inject +/- 10 gray-level compression flicker speckles across the red trail in frameCurr
            Random rng = new Random(42);
            for (int y = redTrail.Top; y < redTrail.Bottom; y += 3)
            {
                for (int x = redTrail.Left; x < redTrail.Right; x += 3)
                {
                    byte noisy = (byte)Math.Clamp(50 + rng.Next(-10, 11), 0, 255);
                    frameCurr.Set(y, x, noisy);
                }
            }

            using Mat activeMask = ActiveMotionFilter.BuildActiveMotionMask(
                binaryForeground,
                frameCurr,
                framePrev,
                framePrevPrev,
                bgGray,
                motionThreshold: 25,
                filterTrails: true);

            Assert.AreEqual(0, Cv2.CountNonZero(activeMask), "Compression flicker over a static red trail must not trigger a green box.");
        }

        [TestMethod]
        public void BuildActiveMotionMask_WhenFilterTrailsDisabled_ReturnsFullForegroundMask()
        {
            using Mat binaryForeground = new Mat(100, 100, MatType.CV_8UC1, new Scalar(0));
            Cv2.Rectangle(binaryForeground, new Rect(10, 10, 30, 30), new Scalar(255), -1);

            using Mat gray = new Mat(100, 100, MatType.CV_8UC1, new Scalar(50));

            using Mat result = ActiveMotionFilter.BuildActiveMotionMask(
                binaryForeground,
                gray,
                gray,
                gray,
                gray,
                motionThreshold: 25,
                filterTrails: false);

            Assert.AreEqual(Cv2.CountNonZero(binaryForeground), Cv2.CountNonZero(result));
        }
    }
}
