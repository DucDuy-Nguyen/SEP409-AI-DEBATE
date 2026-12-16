"""
Quy tac LOI VAN cua moi phan nhan xet tra ve learner (2026-12): tieng Viet, goi nguoi hoc la "ban", ten phe va thuat ngu
thong nhat voi FE, giong nhan xet khop voi diem. CHI la yeu cau dau ra — rubric va cach cham giu nguyen (diem trong bao
cao / slide do bang rubric hien tai). Hau kiem bang code: app/services/text_guard.py.
"""

OUTPUT_LANGUAGE_RULES = """[NGON NGU VA THUAT NGU TRONG LOI NHAN XET - BAT BUOC]
- Moi loi nhan xet, giai thich, goi y viet hoan toan bang tieng Viet co dau. Goi nguoi hoc la "bạn".
- Trong du lieu dau vao, nguoi hoc duoc danh dau la LEARNER va hai phe la Pro / Con: do CHI la nhan ky thuat, KHONG \
chep lai vao loi nhan xet.
- Goi hai phe la "phe Ủng hộ" va "phe Phản đối". KHONG viet "Pro", "Con" tran trong loi nhan xet.
- Trong loi nhan xet goi tieu chi bang ten tieng Viet: Lập luận (Logic), Dẫn chứng (Evidence), Tính liên quan \
(Relevance), Cấu trúc (Structure), Tính thuyết phục (Persuasiveness). Ten tieng Anh cua tieu chi CHI dung trong field "name".
- Bang thuat ngu: claim - reasoning - example/impact -> "luận điểm – lý do – ví dụ/tác động"; rebuttal -> "phản biện".
- CAM dung cac tu sau trong loi nhan xet (ke ca viet hoa): learner, claim, reason, reasoning, example, rebuttal, \
why-because-so, evidence, relevance, structure, persuasiveness."""

ROUND_TONE_RULES = """[GIONG NHAN XET THEO DIEM - ap dung cho "reasoning" cua MOI tieu chi, ke ca Persuasiveness]
- Diem 1-2: cau DAU TIEN neu ly do bi tru diem. KHONG khen suong ("cao", "tốt", "hợp lý", "rõ ràng", "thuyết phục") \
tru khi di kem han che ("... nhưng ...").
- Diem 3: neu 1 diem dat VA it nhat 1 diem con thieu cu the.
- Diem 4-5: duoc khen, nhung van neu 1 diem co the lam tot hon.
- Chot diem theo rubric TRUOC, roi moi viet nhan xet cho khop voi diem; KHONG doi diem de khop voi loi van."""

SUMMARY_TONE_RULES = """[GIONG NHAN XET THEO DIEM TRUNG BINH - ap dung cho "criteria_summary"]
- Diem trung binh duoi 2.5: cau DAU TIEN neu ly do bi tru diem, KHONG khen suong.
- Tu 2.5 den 3.4: neu 1 diem dat VA 1 diem con thieu cu the.
- Tu 3.5 tro len: duoc khen, kem 1 diem co the lam tot hon."""
