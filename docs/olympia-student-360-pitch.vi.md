# Olympia Student 360 — Từ dữ liệu đến thấu hiểu, từ thấu hiểu đến phát triển

*From Data to Understanding, From Understanding to Growth.*

Olympia Student 360 là nền tảng giáo dục lấy học sinh làm trung tâm, giúp nhà trường hiểu từng học sinh và quyết định nên đồng hành với em như thế nào.

## Các đầu ra chính của Olympia Student 360

- **Student Profile — Chân dung toàn diện của học sinh tại từng thời điểm.** Tập hợp điểm và tình hình học tập, ghi nhận tích cực, tín hiệu cần quan tâm và thông tin từ những người trực tiếp đồng hành với học sinh.
- **Student Growth Journey — Hành trình phát triển qua từng năm học.** Theo dõi kết quả học tập qua các kỳ, mục tiêu cá nhân, biện pháp hỗ trợ và tiến bộ sau mỗi lần theo dõi. Giáo viên chủ nhiệm và Advisor dùng các minh chứng này để cùng học sinh xây dựng và rà soát kế hoạch phát triển cá nhân (Individual Development Plan, IDP).
- **Student Portfolio — Hồ sơ năng lực và thành tựu tích lũy sau 11 năm.** Bảng điểm, thành tích, dự án, hoạt động và nhận xét cùng phản ánh hành trình trưởng thành, những nỗ lực, sự tiến bộ, năng lực, phẩm chất và tiềm năng của mỗi học sinh.
- **Transcripts & Scores — Bảng điểm và kết quả học tập.** Tra cứu điểm chi tiết, kết quả từng môn theo học kỳ và điểm cả năm khi có đủ dữ liệu. Đội ngũ học vụ có thể rà soát lịch sử điểm và xuất bảng điểm PDF theo mẫu Olympia để phục vụ tư vấn và chuẩn bị hồ sơ.

## Nền tảng tích hợp dữ liệu (ETL) — Đồng bộ tự động, giảm nhập liệu

Student 360 tự động lấy dữ liệu theo lịch từ các hệ thống đã kết nối, chuẩn hóa thông tin và liên kết bản ghi với hồ sơ học sinh. Quy trình ETL (Extract, Transform, Load) đưa dữ liệu vào Student 360 để dùng cho hồ sơ, bảng điểm và phân tích. Canvas LMS cung cấp dữ liệu môn học, bài tập, tình trạng nộp bài và điểm. SchoolOnline SIS cung cấp danh sách học sinh, lớp, thông tin liên hệ gia đình và kết quả học tập khối 1–4. Điểm khối 5–12 được lấy từ Canvas.

Giáo viên và nhân viên học vụ có thể dùng lại điểm và thông tin học sinh đã có trên hệ thống nguồn, giảm việc nhập lại hoặc ghép bảng tính để chuẩn bị báo cáo. Đội ngũ tập trung cập nhật những thông tin cần ghi nhận trực tiếp, như quan sát của giáo viên, kế hoạch hỗ trợ và phản hồi của gia đình.

## Định hướng và giá trị cốt lõi

### 1. Hiểu đúng ý nghĩa của Student 360

360 có nghĩa là nhìn nhận học sinh một cách toàn diện, đa chiều, từ nhiều góc độ khác nhau. Chân dung của mỗi em bao gồm kết quả học tập, năng lực, tính cách, cảm xúc, hành vi, sức khỏe, kỹ năng xã hội, sở thích, thế mạnh và tiềm năng phát triển.

Để có được chân dung 360 độ, nhà trường cần sự đóng góp của những người và bộ phận tiếp xúc với học sinh trong các hoàn cảnh khác nhau.

- Giáo viên chủ nhiệm.
- Advisor (cố vấn học sinh).
- Giáo viên bộ môn.
- Bộ phận tâm lý học đường.
- Bộ phận hướng nghiệp.
- Bộ phận quản lý học sinh và kỷ luật.
- Bộ phận y tế học đường.
- Bộ phận an ninh, an toàn trường học.
- Bộ phận xe đưa đón học sinh.
- Bộ phận phụ trách hoạt động ngoại khóa, câu lạc bộ.
- Bộ phận thể thao, nghệ thuật và phát triển kỹ năng.
- Bộ phận quản lý bán trú, dinh dưỡng.
- Chính bản thân học sinh.

Mỗi người, mỗi bộ phận có góc nhìn và thông tin riêng về học sinh. Chia sẻ từ gia đình cũng giúp nhà trường hiểu trải nghiệm của các em ngoài lớp học. Dữ liệu đồng bộ từ các phần mềm của trường là một nguồn đầu vào. Hồ sơ 360 độ còn cần những thông tin, nhận xét, quan sát và sự việc có ý nghĩa mà người trực tiếp đồng hành với học sinh chủ động ghi nhận.

Việc nhập liệu cần đơn giản, thuận tiện, tránh trùng lặp, có phân quyền và xác định rõ trách nhiệm của từng bộ phận. Dữ liệu nhạy cảm về sức khỏe, tâm lý và kỷ luật cần được bảo mật phù hợp.

### 2. Từ dữ liệu đến hành động

Dữ liệu là đầu vào, báo cáo là công cụ trung gian, còn sự phát triển của học sinh mới là mục tiêu cuối cùng. Student 360 cần hỗ trợ một chu trình liên tục.

**Thu thập dữ liệu → Tổng hợp → Phân tích → Thấu hiểu học sinh → Xây dựng kế hoạch hành động → Triển khai → Đánh giá sự tiến bộ → Cập nhật dữ liệu.**

Báo cáo cần mô tả tình hình và cung cấp phân tích để người sử dụng có thể thực hiện các bước sau.

- Nhận diện điểm mạnh và tiềm năng của từng học sinh.
- Phát hiện những thay đổi về hành vi, cảm xúc, sức khỏe và học tập.
- Nhận diện những khó khăn và nhu cầu cần hỗ trợ.
- Xác định mục tiêu phát triển phù hợp với từng cá nhân.
- Xây dựng kế hoạch hành động cụ thể, có người chịu trách nhiệm và thời hạn thực hiện.
- Theo dõi, đánh giá và điều chỉnh kế hoạch theo từng giai đoạn.

Các phân tích giúp giáo viên và Advisor biết trường hợp nào cần tìm hiểu thêm. Các tín hiệu phản ánh dữ liệu tại thời điểm xem xét. Giáo viên và Advisor chịu trách nhiệm đưa ra nhận định chuyên môn dựa trên bối cảnh của học sinh, trao đổi trực tiếp và quan sát của những người đồng hành.

### 3. Giáo viên chủ nhiệm và Advisor là người sử dụng chính

Để phát triển tối đa tiềm năng của mỗi học sinh, giáo viên chủ nhiệm và Advisor cần sử dụng Student 360 trong công việc hằng ngày. Họ trực tiếp đồng hành với học sinh và có trách nhiệm thực hiện các công việc sau.

- Tiếp nhận và phân tích thông tin đa chiều từ các bộ phận.
- Thấu hiểu đặc điểm, năng lực, nhu cầu và tiềm năng của từng học sinh.
- Trao đổi, tư vấn và giúp học sinh xác định mục tiêu phát triển cá nhân.
- Xây dựng kế hoạch phát triển cá nhân (Individual Development Plan, IDP).
- Kết nối các bộ phận chuyên môn để triển khai kế hoạch.
- Theo dõi, đánh giá sự tiến bộ và điều chỉnh kế hoạch.

Student 360 cần giúp giáo viên chủ nhiệm và Advisor giảm thời gian tổng hợp thông tin để dành nhiều thời gian hơn cho việc đồng hành, tư vấn và phát triển học sinh.

### 4. Nền tảng giáo dục lấy học sinh làm trung tâm

Student 360 được định hướng là một *Student-Centered Education Platform*. Báo cáo và chỉ số phục vụ việc hỗ trợ học sinh, phối hợp giữa các bộ phận và ra quyết định ở cấp quản lý. Mỗi bên có một vai trò trong quá trình đó.

- **Học sinh** là trung tâm và là người trực tiếp thụ hưởng.
- **Giáo viên chủ nhiệm và Advisor** là người sử dụng chính, đồng hành với học sinh và điều phối quá trình phát triển của các em.
- **Giáo viên bộ môn và các bộ phận liên quan** đóng góp dữ liệu, chia sẻ thông tin và phối hợp thực hiện kế hoạch hành động.
- **Ban Giám hiệu** sử dụng nền tảng ở cấp quản lý để định hướng, giám sát, đánh giá chất lượng giáo dục, hỗ trợ giáo viên và phân bổ nguồn lực phù hợp.

Student 360 cần kết nối tất cả những người có liên quan đến học sinh, giúp thông tin từ từng bộ phận được chia sẻ đúng phạm vi và được sử dụng khi phối hợp hỗ trợ các em.

## Các tính năng phục vụ công việc hằng ngày

### Workspace — Giáo viên tự khám phá dữ liệu và xây dựng biểu đồ

**Workspace mang cách phân tích tương tác quen thuộc của Power BI vào công việc hằng ngày của giáo viên.** Mỗi giáo viên được cấp quyền có thể tạo không gian làm việc riêng, bắt đầu từ mẫu có sẵn hoặc tự xây dựng biểu đồ theo câu hỏi của mình. Ngay trong trình duyệt, giáo viên có thể làm việc với dữ liệu thực tế của lớp và học sinh mình phụ trách.

- **Tự chọn cách phân tích.** Dùng các chỉ số có sẵn hoặc chọn tập dữ liệu chi tiết, cách nhóm, số đo và loại biểu đồ phù hợp. Chẳng hạn, giáo viên có thể dùng biểu đồ cột để đếm số bài trên Canvas theo trạng thái nộp hoặc dùng biểu đồ đường để xem điểm trung bình theo tháng.
- **Tương tác với biểu đồ.** Đổi bộ lọc theo năm học, học kỳ, khối, lớp hoặc môn học tùy tập dữ liệu. Với biểu đồ hỗ trợ xem chi tiết, giáo viên có thể bấm vào một cột hoặc điểm để xem các bản ghi liên quan rồi mở hồ sơ học sinh trong phạm vi được cấp quyền.
- **Lưu và chia sẻ.** Giữ lại bộ biểu đồ để dùng trong các buổi rà soát định kỳ hoặc chia sẻ Workspace với đồng nghiệp được chọn. Người nhận xem dữ liệu theo quyền truy cập của mình.

Ví dụ, trước buổi rà soát hằng tháng, giáo viên chủ nhiệm lọc Workspace về lớp mình, xem số bài nộp muộn theo tháng rồi mở các bản ghi của tháng có số bài nộp muộn tăng rõ rệt. Nhờ vậy, giáo viên có thể biết tình trạng tập trung ở một vài em hay xuất hiện ở nhiều học sinh để chọn cách trao đổi phù hợp.

### Transcripts — Theo dõi kết quả học tập qua nhiều năm

Transcripts giúp đội ngũ học vụ tra cứu bảng điểm từng học sinh và xem tổng hợp theo năm học, học kỳ hoặc khối lớp. Với khối 1–4, nhà trường xem điểm và nhận xét theo từng đợt đánh giá từ SchoolOnline. Với khối 5–12, nhà trường xem điểm từng môn và kết quả học kỳ, cả năm từ dữ liệu Canvas. Giáo viên có thể mở phần Học tập trong hồ sơ học sinh để xem thêm điểm bài tập và tình trạng nộp bài trên Canvas.

Nhân sự được phân quyền có thể rà soát bản xem, bổ sung tên môn chính thức, tín chỉ và ghi chú, đồng thời nhập thông tin IB do nhà trường xác nhận. Khi cần chuẩn bị hồ sơ, nhà trường có thể tải PDF trên mẫu tiêu đề Olympia theo bốn định dạng gồm **song ngữ thang điểm 10, song ngữ GPA, GPA quốc tế và IB**. Bảng điểm cung cấp minh chứng học thuật cho các buổi tư vấn và hồ sơ học tập dài hạn.

### At Risk — Phát hiện sớm học sinh có thể cần hỗ trợ

At Risk đưa ra danh sách ưu tiên theo các ngưỡng nhà trường cấu hình. Hệ thống hiện xét các tín hiệu như điểm trung bình Canvas dưới ngưỡng, ghi nhận hành vi đáng lưu ý và vi phạm khi sử dụng xe đưa đón. Danh sách hiển thị mức ưu tiên và lý do để người được phân quyền biết nên xem hồ sơ nào trước và cần xác minh điều gì.

Giáo viên chủ nhiệm và Advisor đối chiếu tín hiệu với bối cảnh, trao đổi với học sinh và dùng nhận định chuyên môn để quyết định bước tiếp theo. Trong **Support Actions**, đội ngũ có thể ghi mục tiêu, biện pháp hỗ trợ, ngày theo dõi lại và kết quả. Qua các lần rà soát, người phụ trách có thể đánh giá biện pháp nào đã giúp học sinh tiến bộ và khi nào cần điều chỉnh.

### Commendations — Nhận diện những nỗ lực đáng ghi nhận

Commendations gợi ý học sinh đủ tiêu chí ghi nhận dựa trên kết quả học tập hoặc các hành vi tích cực được ghi nhận, cùng điều kiện về an toàn xe đưa đón theo cấu hình của trường. Giáo viên có thể xem căn cứ của đề xuất và ghi nhận cụ thể những đóng góp như hỗ trợ bạn học, tham gia tích cực hay thể hiện nỗ lực nổi bật.

Ví dụ, một học sinh thường xuyên giúp bạn trong giờ học có thể được chú ý qua các ghi nhận tích cực. Advisor có thể dùng minh chứng đó khi trao đổi với em và tìm cơ hội để em phát huy thế mạnh. Nhà trường quyết định hình thức ghi nhận phù hợp với từng trường hợp.

### Quản lý truy cập (RBAC) — Cấp quyền theo trách nhiệm và phạm vi phụ trách

Student 360 kết hợp vai trò tài khoản với phạm vi dữ liệu được giao. Quản trị viên có thể cấu hình quyền theo lớp chủ nhiệm, khối, cấp học hoặc môn học tùy nhiệm vụ. Các mảng như y tế, tâm lý học đường, xe đưa đón và hướng nghiệp có phạm vi truy cập riêng. Hệ thống kiểm tra quyền khi xử lý yêu cầu truy cập dữ liệu, kể cả khi mở báo cáo qua Workspace được chia sẻ.

Chẳng hạn, giáo viên chủ nhiệm có thể được giao dữ liệu của lớp mình, còn trưởng bộ môn được cấp quyền theo các môn phụ trách. Nhân sự học vụ được phép cập nhật bảng điểm có thể bổ sung thông tin chính thức trong Transcripts. Cách cấp quyền này giúp mỗi người có thông tin cần thiết để phối hợp, đồng thời giới hạn dữ liệu nhạy cảm theo nhiệm vụ.

### Form Builder — Thu thập thông tin từ phụ huynh ngay trong Student 360

Form Builder có quy trình quen thuộc như Microsoft Forms và Google Forms. Nhân sự được cấp quyền có thể tự thiết kế, xem trước, chia sẻ biểu mẫu qua đường dẫn và theo dõi phản hồi. Điểm hữu ích với Olympia là mỗi phản hồi được lưu cùng mã học sinh, giúp nhà trường tổng hợp theo học sinh, lớp và khối.

- **Thiết kế linh hoạt.** Chia biểu mẫu thành nhiều phần, thêm câu trả lời ngắn hoặc dài, câu hỏi chọn một hoặc nhiều đáp án, danh sách thả xuống, thang điểm, đánh giá sao, câu hỏi dạng lưới, ngày và giờ. Có thể đặt câu bắt buộc, kiểm tra định dạng câu trả lời và điều hướng đến câu hỏi hoặc phần phù hợp theo đáp án đã chọn.
- **Chia sẻ và nhận phản hồi.** Đặt thời gian mở, đóng, giới hạn số phản hồi, cấu hình việc gửi nhiều lần và soạn lời xác nhận. Phụ huynh mở đường dẫn và tra cứu học sinh bằng mã học sinh hoặc email, số điện thoại đã lưu để gửi phản hồi gắn với đúng hồ sơ.
- **Xem và xuất kết quả.** Đội ngũ phụ trách xem từng phản hồi trong Student 360 hoặc tải Excel có mã học sinh, lớp, khối và thời điểm gửi để tổng hợp và xử lý tiếp.

Ví dụ, trong biểu mẫu đăng ký hoạt động ngoại khóa, phụ huynh chọn “Có tham gia” sẽ được hỏi thêm về lựa chọn hoạt động và thời gian phù hợp. Nhà trường có thể dùng cùng quy trình để thu ý kiến gia đình, cập nhật thông tin đầu năm hoặc nhận đăng ký sự kiện.

## Nguyên tắc xây dựng và đánh giá hiệu quả Student 360

Thiết kế phần mềm cần xuất phát từ nhu cầu thực tế của giáo viên chủ nhiệm, Advisor và mục tiêu phát triển học sinh. Các báo cáo dành cho Ban Giám hiệu được xác định từ nhu cầu sử dụng và những quyết định cần đưa ra. Giáo viên chủ nhiệm và Advisor cần trực tiếp tham gia xác định yêu cầu, thiết kế chức năng, thử nghiệm trải nghiệm sử dụng và đánh giá hiệu quả phần mềm.

Số lượng báo cáo, giao diện và khối lượng dữ liệu tích hợp là những yếu tố có thể xem xét trong quá trình triển khai. Nhà trường đánh giá thành công của Student 360 bằng khả năng thực hiện các mục tiêu sau.

- Giúp giáo viên chủ nhiệm và Advisor hiểu học sinh tốt hơn.
- Hình thành văn hóa chia sẻ thông tin và phối hợp giữa các bộ phận trong nhà trường.
- Phát hiện sớm những vấn đề cần hỗ trợ.
- Cá nhân hóa quá trình giáo dục.
- Phát hiện và phát triển tiềm năng của từng học sinh.
- Tạo ra những tiến bộ thực chất trong hành trình trưởng thành của các em.

Qua từng giai đoạn, nhà trường dùng hồ sơ để hiểu học sinh đang ở đâu trên hành trình phát triển và xác định việc cần làm để giúp mỗi em trở thành phiên bản tốt nhất của chính mình.

Trước khi thống nhất các báo cáo và tiêu chí nghiệm thu Student 360, nhà trường cần trả lời sáu câu hỏi cho từng loại báo cáo.

1. Ai sử dụng báo cáo này?
2. Họ cần giải quyết vấn đề gì?
3. Họ cần xem báo cáo vào thời điểm nào và với tần suất nào?
4. Sau khi xem, họ sẽ quyết định hoặc thực hiện việc gì?
5. Dữ liệu hiện có đã đủ để đưa ra quyết định đó chưa?
6. Ai được xem, cập nhật hoặc chia sẻ thông tin, và dữ liệu học sinh cần được bảo vệ như thế nào?
