;;; ==========================================================================
;;; CHƯƠNG TRÌNH AUTOLISP: PICK TOẠ ĐỘ ĐIỂM RA MÀN HÌNH (CHUẨN TRẮC ĐỊA VN)
;;; Tác giả: Chuyên gia AutoLISP & Trắc địa Civil 3D
;;; ==========================================================================
;;; [NHẬT KÝ CẬP NHẬT]
;;; Phiên bản : 1.0.0 (Release)
;;; Ngày       : 12/10/2026
;;; Tính năng : 
;;;   - Lấy tọa độ điểm theo chuẩn Trắc địa Việt Nam (X = Northing, Y = Easting, H = Elevation).
;;;   - Sử dụng entmake vẽ đường dóng và MText, tương thích đa nền tảng, chống bắt điểm sai.
;;;   - Cơ chế bẫy lỗi *error* khôi phục triệt để biến hệ thống, chống tràn RAM.
;;;   - Tự động nhớ chiều cao chữ gần nhất của người dùng.
;;; ==========================================================================

(vl-load-com)

;;; --------------------------------------------------------------------------
;;; HÀM CON: BẪY LỖI HỆ THỐNG
;;; --------------------------------------------------------------------------
(defun PKTD:ErrorHandler (str_msg / )
  (if (not (member str_msg '("Function cancelled" "quit / exit abort")))
    (princ (strcat "\n[Lỗi]: " str_msg))
  )
  ;; Khôi phục biến hệ thống
  (if *PKTD:OldOsm* (setvar "OSMODE" *PKTD:OldOsm*))
  (if *PKTD:OldEcho* (setvar "CMDECHO" *PKTD:OldEcho*))
  (if *PKTD:OldClayer* (setvar "CLAYER" *PKTD:OldClayer*))
  (setq *error* *PKTD:OldError*)
  (princ "\n[PKTD] Đã khôi phục trạng thái ban đầu.")
  (princ)
)

;;; --------------------------------------------------------------------------
;;; HÀM CON: TẠO MTEXT BẰNG ENTMAKE (KHÔNG PHỤ THUỘC LỆNH COMMAND)
;;; --------------------------------------------------------------------------
(defun PKTD:MakeMText (pt_ins str_content r_height int_attach / lst_dxf)
  (setq lst_dxf
    (list
      '(0 . "MTEXT")
      '(100 . "AcDbEntity")
      '(100 . "AcDbMText")
      (cons 10 pt_ins)
      (cons 40 r_height)
      (cons 71 int_attach)  ; 1 = Top-Left, 3 = Top-Right, 7 = Bottom-Left, v.v.
      (cons 1 str_content)
      '(50 . 0.0)           ; Góc xoay ngang 0 độ
    )
  )
  (entmake lst_dxf)
)

;;; --------------------------------------------------------------------------
;;; HÀM CON: TẠO ĐƯỜNG DÓNG (LINE) BẰNG ENTMAKE
;;; --------------------------------------------------------------------------
(defun PKTD:MakeLine (pt_start pt_end / lst_dxf)
  (setq lst_dxf
    (list
      '(0 . "LINE")
      '(100 . "AcDbEntity")
      '(100 . "AcDbLine")
      (cons 10 pt_start)
      (cons 11 pt_end)
    )
  )
  (entmake lst_dxf)
)

;;; --------------------------------------------------------------------------
;;; HÀM CHÍNH: LỆNH PKTD
;;; --------------------------------------------------------------------------
(defun c:PKTD ( / 
                *PKTD:OldError* *PKTD:OldOsm* *PKTD:OldEcho* *PKTD:OldClayer*
                pt_pick pt_label pt_text_ins pt_knee
                str_x str_y str_z str_full
                r_txt_h r_offset int_attach
              )
  ;; 1. Sao lưu biến hệ thống và cài đặt bẫy lỗi
  (setq *PKTD:OldError*  *error*
        *error*          PKTD:ErrorHandler
        *PKTD:OldEcho*   (getvar "CMDECHO")
        *PKTD:OldOsm*    (getvar "OSMODE")
        *PKTD:OldClayer* (getvar "CLAYER")
  )
  (setvar "CMDECHO" 0)

  ;; 2. Cài đặt chiều cao chữ mặc định
  (if (null *PKTD:TextHeight*)
    (setq *PKTD:TextHeight* (if (> (getvar "TEXTSIZE") 0) (getvar "TEXTSIZE") 2.0))
  )
  (setq r_txt_h (getreal (strcat "\nNhập chiều cao chữ <" (rtos *PKTD:TextHeight* 2 2) ">: ")))
  (if r_txt_h
    (setq *PKTD:TextHeight* r_txt_h)
    (setq r_txt_h *PKTD:TextHeight*)
  )

  ;; 3. Vòng lặp cho phép pick liên tục nhiều điểm
  (while (setq pt_pick (getpoint "\nChọn điểm cần lấy tọa độ (hoặc Enter để dừng): "))
    (if (setq pt_label (getpoint pt_pick "\nChọn vị trí đặt chữ tọa độ: "))
      (progn
        ;; Chuyển đổi tọa độ:
        ;; Chuẩn trắc địa VN: X là Northing (trục Y trong CAD), Y là Easting (trục X trong CAD)
        (setq str_x (rtos (cadr pt_pick) 2 3))  ; Northing (CAD Y)
        (setq str_y (rtos (car pt_pick) 2 3))   ; Easting (CAD X)
        (setq str_z (rtos (caddr pt_pick) 2 3)) ; Cao độ (CAD Z)

        ;; Chuỗi hiển thị 3 dòng
        (setq str_full (strcat "X: " str_x "\\P"
                               "Y: " str_y "\\P"
                               "H: " str_z))

        (setq r_offset (* r_txt_h 0.5))

        ;; Xác định hướng đặt chữ (trái hay phải điểm pick)
        (if (>= (car pt_label) (car pt_pick))
          ;; Đặt sang phải
          (progn
            (setq pt_knee (list (+ (car pt_label) (* r_txt_h 3.0)) (cadr pt_label) 0.0))
            (setq pt_text_ins (list (+ (car pt_label) (* r_txt_h 0.2)) (+ (cadr pt_label) r_offset) 0.0))
            (setq int_attach 7) ; Bottom-Left
          )
          ;; Đặt sang trái
          (progn
            (setq pt_knee (list (- (car pt_label) (* r_txt_h 3.0)) (cadr pt_label) 0.0))
            (setq pt_text_ins (list (- (car pt_label) (* r_txt_h 0.2)) (+ (cadr pt_label) r_offset) 0.0))
            (setq int_attach 9) ; Bottom-Right
          )
        )

        ;; Vẽ đường dóng dẫn từ điểm đo tới vị trí đặt
        (PKTD:MakeLine (list (car pt_pick) (cadr pt_pick) 0.0) (list (car pt_label) (cadr pt_label) 0.0))
        (PKTD:MakeLine (list (car pt_label) (cadr pt_label) 0.0) pt_knee)

        ;; Tạo Text hiển thị
        (PKTD:MakeMText pt_text_ins str_full r_txt_h int_attach)
      )
    )
  )

  ;; 4. Hoàn tất & Khôi phục biến
  (setvar "OSMODE" *PKTD:OldOsm*)
  (setvar "CMDECHO" *PKTD:OldEcho*)
  (setq *error* *PKTD:OldError*)
  (princ "\n[PKTD] Đã hoàn thành pick tọa độ.")
  (princ)
)

(princ "\n[PKTD] Đã load LISP Pick Tọa Độ Điểm. Gõ lệnh PKTD để sử dụng.")
(princ)
