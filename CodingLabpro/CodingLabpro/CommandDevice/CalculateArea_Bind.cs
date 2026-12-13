using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CodingLabpro.CommandDevice
{
    public class CalculateArea_Bind : EntityValidator
    {
        [Required]
        public double MoveStepX { get; set; }
        [Required]
        public double MoveStepY { get; set; }
        [Required]
        [Range(10, 25, ErrorMessage = "กรุณาเลือกค่าขอบเขตพื้นที่ช่วง 10-25mm")]
        public int? TotalAreaX { get; set; }
        [Required]
        [Range(10, 25, ErrorMessage = "กรุณาเลือกค่าขอบเขตพื้นที่ช่วง 10-25mm")]
        public int? TotalAreaY { get; set; }
        [Required(ErrorMessage = "กรุณาเลือกค่าเวลาการเคลื่อนที่")]
        public int? DelayStepping { get; set; }
        [Required(ErrorMessage = "กรุณาเลือกหน่วยการวัด")]
        public string UnitX { get; set; }
        [Required(ErrorMessage = "กรุณาเลือกหน่วยการวัด")]
        public string UnitY { get; set; }


        private double UnitToPrefix(string UnitY)
        {
            switch (UnitY)
            {
                case "cm":
                    return 1E-2;
                case "mm":
                    return 1E-3;
                case "μm":
                    return 1E-6;
                default:
                    return 0;

            }
        }

        public int ReturnTimer()
        {
            int Timer = (int)DelayStepping;
            Debug.WriteLine($"[timer Motor] = {Timer} ms");
            return Timer;
        }

        public Double CalculateStepX()
        {
            double StepX = MoveStepX * UnitToPrefix(UnitX) / Math.Pow(10, -3);
            Debug.WriteLine($"[Step X] = {StepX} ");
            return StepX;
        }

        public Double CalculateStepY()
        {
            double StepY = MoveStepY * UnitToPrefix(UnitY) / Math.Pow(10, -3);
            Debug.WriteLine($"[Step Y] = {StepY} ");
            return StepY;
        }

        public int CalAreaScanningX()
        {
            int LoopAreaX = (int)Math.Round((double)(TotalAreaX * 1E-3) / (MoveStepX * UnitToPrefix(UnitX)));
            Debug.WriteLine($"[X loop] {LoopAreaX.ToString()}, [Total Area X:] {TotalAreaX}, [Movement Step X:] {MoveStepX}, [Unit X:] {UnitToPrefix(UnitX)}");
            return LoopAreaX;
        }

        public int CalAreaScanningY()
        {
            int LoopAreaY = (int)Math.Round((double)(TotalAreaY * 1E-3) / (MoveStepY * UnitToPrefix(UnitY)));
            Debug.WriteLine($"[Y loop] {LoopAreaY.ToString()}, [Total Area Y:] {TotalAreaY}, [Movement Step Y:] {MoveStepY}, [Unit Y:] {UnitToPrefix(UnitY)}");
            return LoopAreaY;

        }
    }


}
