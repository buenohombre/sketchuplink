require 'fileutils'
require 'securerandom'
require 'tmpdir'

module SketchupLink
  # Generates native SketchUp LayOut (.layout) technical furniture drawings using
  # the SketchUp 2023 LayOut Ruby API (A4 landscape, summary specification + 3D view
  # on page 1, then one page per unique deduplicated panel with flat-face drilling map,
  # unfolded 4-edge strips, edge banding colors, and hole coordinates table).
  class LayoutExporter
    MM_PER_INCH = 25.4
    PAGE_W_MM = 297.0
    PAGE_H_MM = 210.0
    MARGIN_MM = 10.0
    FRAME_W_MM = PAGE_W_MM - 2.0 * MARGIN_MM
    FRAME_H_MM = PAGE_H_MM - 2.0 * MARGIN_MM
    HEADER_H_MM = 12.0

    SPEC_ROWS_PER_PAGE = 22
    HOLES_ROWS_FIRST_PAGE = 25
    HOLES_ROWS_CONT_PAGE = 32

    SPEC_TABLE_HEADERS = ['Поз.', 'Контейнер', 'Готовый, мм', 'Распил, мм', 'Кромка', 'Отв.', 'Кол-во'].freeze
    SPEC_TABLE_BASE_WIDTHS = [13.0, 42.5, 26.0, 22.5, 28.5, 11.0, 15.5].freeze
    SPEC_HEADER_H_MM = 7.5
    SPEC_MIN_ROW_H_MM = 6.6
    SPEC_ROW_PAD_MM = 3.0
    SPEC_ROW_LINE_H_MM = 3.6
    SPEC_CELL_FONT_SIZE = 6.8
    SPEC_CELL_H_PAD_MM = 4.0
    SPEC_PAGE1_W_MM = 159.0
    SPEC_CONT_W_MM = 271.0
    SPEC_MAX_H_MM = 172.0

    PANEL_INFO_CARD_W_MM = 92.0
    PANEL_INFO_CARD_MIN_H_MM = 36.5
    PANEL_INFO_FONT_SIZE = 6.6
    PANEL_RIGHT_COL_MAX_H_MM = 172.0
    PANEL_CARD_HOLES_GAP_MM = 3.0

    PROC_TABLE_HEADERS = ['№', 'Категория', 'Наименование', 'Ед.', 'По проекту', 'К закупке', 'Примечание'].freeze
    PROC_TABLE_WIDTHS = [11.0, 28.0, 96.0, 14.0, 24.0, 26.0, 72.0].freeze
    PROC_HEADER_H_MM = 7.8
    PROC_MIN_ROW_H_MM = 7.0
    PROC_ROW_PAD_MM = 3.2
    PROC_ROW_LINE_H_MM = 3.8
    PROC_CELL_FONT_SIZE = 7.2
    PROC_CELL_H_PAD_MM = 4.0
    PROC_TABLE_W_MM = 271.0
    PROC_MAX_H_MM = 172.0
    PROC_NOTES_GAP_MM = 5.0
    STANDARD_SHEET_AREA_SQM = 5.796 # 2800 x 2070 mm

    NICE_SCALES = [1.0, 1.5, 2.0, 2.5, 3.0, 4.0, 5.0, 6.0, 8.0, 10.0, 12.0, 15.0, 20.0, 25.0, 30.0, 40.0, 50.0].freeze

    FONT_FAMILY = 'Arial'.freeze

    COLOR_INK = Sketchup::Color.new(15, 23, 42)
    COLOR_MUTED = Sketchup::Color.new(71, 85, 105)
    COLOR_BORDER = Sketchup::Color.new(148, 163, 184)
    COLOR_GRID = Sketchup::Color.new(203, 213, 225)
    COLOR_HEADER_BG = Sketchup::Color.new(241, 245, 249)
    COLOR_PANEL_BG = Sketchup::Color.new(248, 250, 252)
    COLOR_STRIP_DRILLED_BG = Sketchup::Color.new(255, 251, 235)
    COLOR_WHITE = Sketchup::Color.new(255, 255, 255)
    COLOR_BADGE_BG = Sketchup::Color.new(15, 23, 42)
    COLOR_TABLE_HEADER_BG = Sketchup::Color.new(226, 232, 240)
    COLOR_DIM = Sketchup::Color.new(51, 65, 85)
    COLOR_GUIDE = Sketchup::Color.new(148, 163, 184)
    COLOR_AXIS = Sketchup::Color.new(220, 38, 38)

    COLOR_EDGE_THIN = Sketchup::Color.new(56, 189, 248)   # <= 0.6 mm
    COLOR_EDGE_MED = Sketchup::Color.new(250, 204, 21)    # <= 1.2 mm
    COLOR_EDGE_THICK = Sketchup::Color.new(244, 63, 94)   # > 1.2 mm

    COLOR_FACE5_STROKE = Sketchup::Color.new(3, 105, 161)
    COLOR_FACE5_FILL = Sketchup::Color.new(224, 242, 254)
    COLOR_FACE6_STROKE = Sketchup::Color.new(147, 51, 234)
    COLOR_FACE6_FILL = Sketchup::Color.new(243, 232, 255)
    COLOR_EDGE_HOLE_STROKE = Sketchup::Color.new(180, 83, 9)
    COLOR_EDGE_HOLE_FILL = Sketchup::Color.new(254, 243, 199)
    COLOR_CUTOUT_STROKE = Sketchup::Color.new(190, 24, 93)
    COLOR_CUTOUT_FILL = Sketchup::Color.new(252, 231, 243)

    HOLE_KIND_LABELS = {
      'rastex_cam' => 'Rastex чаш.',
      'rastex_edge' => 'Rastex ввод',
      'rastex_bolt' => 'Rastex шток',
      'rastex' => 'Rastex 15',
      'dowel' => 'Шкант',
      'system32' => 'Мастер 32',
      'custom' => 'Отверстие'
    }.freeze

    def initialize(spec, model: Sketchup.active_model)
      @spec = spec
      @model = model
      @unique_panels = spec['unique_panels'] || []
      @summary = spec['summary'] || {}
      @has_3d_view = false
      @view_3d_warning = nil
    end

    # Builds the .layout file at output_path and returns metadata hash.
    def export(output_path)
      raise 'LayOut Ruby API is unavailable in this SketchUp edition.' unless defined?(Layout::Document)

      FileUtils.mkdir_p(File.dirname(output_path))
      tmp_skp = capture_model_snapshot

      begin
        doc = Layout::Document.new
        configure_document(doc)

        layers = setup_layers(doc)
        total_pages = calculate_total_pages

        page_num = 1
        page_num = build_specification_pages(doc, layers, tmp_skp, page_num, total_pages)
        page_num = build_procurement_pages(doc, layers, page_num, total_pages)
        build_panel_pages(doc, layers, page_num, total_pages)

        doc.save(output_path)
        size_bytes = File.size(output_path)
        result = {
          file_path: output_path,
          page_count: doc.pages.length,
          size_bytes: size_bytes,
          has_3d_view: @has_3d_view
        }
        result[:view_3d_warning] = @view_3d_warning if @view_3d_warning
        result
      ensure
        File.delete(tmp_skp) if tmp_skp && File.exist?(tmp_skp)
      end
    end

    private

    def mm(value)
      value.to_f / MM_PER_INCH
    end

    def pt2d(x_mm, y_mm)
      Geom::Point2d.new(mm(x_mm), mm(y_mm))
    end

    def bounds2d(x_mm, y_mm, w_mm, h_mm)
      Geom::Bounds2d.new(mm(x_mm), mm(y_mm), mm(w_mm), mm(h_mm))
    end

    def configure_document(doc)
      doc.units = Layout::Document::DECIMAL_MILLIMETERS
      page_info = doc.page_info
      page_info.width = mm(PAGE_W_MM)
      page_info.height = mm(PAGE_H_MM)
      page_info.display_resolution = Layout::PageInfo::RESOLUTION_HIGH if page_info.respond_to?(:display_resolution=)
      page_info.output_resolution = Layout::PageInfo::RESOLUTION_HIGH if page_info.respond_to?(:output_resolution=)
    end

    def setup_layers(doc)
      {
        frame: doc.layers.add('Рамка и штамп'),
        drawing: doc.layers.add('Чертёж'),
        model: doc.layers.add('3D Модель'),
        drilling: doc.layers.add('Присадка'),
        annot: doc.layers.add('Размеры и таблицы')
      }
    end

    def calculate_total_pages
      spec_pages = [spec_pages_plan.length, 1].max
      proc_pages = [procurement_pages_plan.length, 1].max
      panel_pages = @unique_panels.sum do |panel|
        hole_count = (panel['holes'] || []).length
        first_page_cap = holes_first_page_for(panel)
        if hole_count <= first_page_cap
          1
        else
          1 + ((hole_count - first_page_cap).to_f / HOLES_ROWS_CONT_PAGE).ceil
        end
      end
      spec_pages + proc_pages + panel_pages
    end

    def capture_model_snapshot
      unless @model && @model.entities.length > 0
        @view_3d_warning = 'Active SketchUp model has no entities.'
        return nil
      end

      # Collect the outermost SketchUp groups representing the panels in this drawing spec
      # (or all top-level containers of the project if loaded).
      target_groups = collect_snapshot_groups
      if target_groups.empty?
        @view_3d_warning = "Project #{@spec['project_id']} is not loaded in the active SketchUp model."
        return nil
      end

      tmp_path = File.join(Dir.tmpdir, "sketchuplink_3d_#{SecureRandom.hex(6)}.skp")

      # Build an isolated ComponentDefinition containing instances of the target groups
      # with their world transformations, save it as a standalone .skp, and abort the
      # operation so the user's SketchUp model and undo stack remain completely untouched.
      saved = false
      @snapshot_corners = nil
      @model.start_operation('SketchupLink LayOut 3D Snapshot', true)
      begin
        snap_def = @model.definitions.add("SketchupLinkSnapshot_#{SecureRandom.hex(4)}")
        target_groups.each do |grp, world_tr|
          snap_def.entities.add_instance(grp.definition, world_tr)
        end
        bb = snap_def.bounds
        if bb && !bb.empty?
          offset = Geom::Transformation.translation(Geom::Point3d.new(0, 0, 0) - bb.center)
          snap_def.entities.transform_entities(offset, snap_def.entities.to_a)
          # Compute transformed corners directly (snap_def.bounds is cached before commit).
          @snapshot_corners = (0..7).map { |i| bb.corner(i).transform(offset) }
        end
        saved = snap_def.save_as(tmp_path)
      ensure
        @model.abort_operation
      end

      if saved && File.exist?(tmp_path)
        tmp_path
      else
        @view_3d_warning = 'ComponentDefinition#save_as returned false.'
        nil
      end
    rescue StandardError => error
      @view_3d_warning = "3D snapshot failed: #{error.class}: #{error.message}"
      puts "SketchUp Link LayOut export could not save 3D snapshot: #{@view_3d_warning}"
      nil
    end

    # Finds the SketchUp groups (with world transformations) belonging to this drawing spec.
    def collect_snapshot_groups
      registry = SketchupLink.object_registry
      panel_ids = @unique_panels.flat_map { |p| p['panel_ids'] || [] }.uniq

      # Prefer the exact Panel groups referenced by the drawing spec (works both for
      # whole-project exports and single-container exports without grabbing unrelated objects).
      panel_entries = []
      panel_ids.each do |pid|
        obj = registry.find(pid)
        next unless obj.is_a?(Panel)

        grp = obj.entity(@model)
        next unless grp && grp.valid?

        panel_entries << [grp, obj.world_transformation(@model)]
      end
      return panel_entries unless panel_entries.empty?

      # Fallback: if panel IDs were not passed, include top-level containers of the project.
      project_id = @spec['project_id']
      active_id = ProjectSync.active_project_id(@model)
      return [] unless project_id && !project_id.empty?

      registry.root_containers.each_with_object([]) do |container, acc|
        next unless (container.project_id || active_id) == project_id

        grp = container.entity(@model)
        next unless grp && grp.valid?

        acc << [grp, grp.transformation]
      end
    end

    # --- Page Frame & Title Bar ------------------------------------------------

    def draw_page_frame(doc, layers, page, title:, page_num:, total_pages:, badge_text: nil)
      # Outer page border
      add_rect(doc, layers[:frame], page, MARGIN_MM, MARGIN_MM, FRAME_W_MM, FRAME_H_MM,
               stroke_color: COLOR_INK, stroke_width: 0.75, fill_color: nil)

      # Header background bar
      add_rect(doc, layers[:frame], page, MARGIN_MM, MARGIN_MM, FRAME_W_MM, HEADER_H_MM,
               stroke_color: COLOR_INK, stroke_width: 0.75, fill_color: COLOR_HEADER_BG)

      # Title on the left
      add_anchored_text(doc, layers[:frame], page, title, MARGIN_MM + 3.5, MARGIN_MM + HEADER_H_MM / 2.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 10.0, bold: true, color: COLOR_INK)

      # Optional highlighted quantity badge
      if badge_text && !badge_text.empty?
        bx = PAGE_W_MM - MARGIN_MM - 82.0
        by = MARGIN_MM + 1.8
        bw = 38.0
        bh = HEADER_H_MM - 3.6
        add_rect(doc, layers[:frame], page, bx, by, bw, bh,
                 stroke_color: COLOR_BADGE_BG, stroke_width: 0.5, fill_color: COLOR_BADGE_BG)
        add_anchored_text(doc, layers[:frame], page, badge_text, bx + bw / 2.0, by + bh / 2.0,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER,
                          size: 9.0, bold: true, color: COLOR_WHITE, align: Layout::Style::ALIGN_CENTER)
      end

      # Right meta (date & sheet counter)
      meta = "#{@spec['generated_at']}  |  Лист #{page_num} / #{total_pages}"
      add_anchored_text(doc, layers[:frame], page, meta, PAGE_W_MM - MARGIN_MM - 3.5, MARGIN_MM + HEADER_H_MM / 2.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT,
                        size: 7.5, bold: false, color: COLOR_MUTED, align: Layout::Style::ALIGN_RIGHT)
    end

    # --- Page 1+: Specification & 3D View --------------------------------------

    def build_specification_pages(doc, layers, tmp_skp, start_page_num, total_pages)
      pages_plan = spec_pages_plan
      page_num = start_page_num

      pages_plan.each_with_index do |plan, idx|
        page = if idx == 0
                 p = doc.pages.first
                 p.name = 'Спецификация'
                 p
               else
                 doc.pages.add("Спецификация (#{idx + 1})")
               end

        title = idx == 0 ? "#{@spec['drawing_name']} — Спецификация деталей" : "#{@spec['drawing_name']} — Спецификация (продолж.)"
        draw_page_frame(doc, layers, page, title: title, page_num: page_num, total_pages: total_pages)

        if idx == 0
          draw_3d_viewport_panel(doc, layers, page, tmp_skp, 13.0, 25.0, 108.0, 108.0)
          draw_project_summary_card(doc, layers, page, 13.0, 136.0, 108.0, 61.0)
          draw_spec_table(doc, layers, page, plan, 125.0, 25.0)
        else
          draw_spec_table(doc, layers, page, plan, 13.0, 25.0)
        end

        page_num += 1
      end

      page_num
    end

    def draw_3d_viewport_panel(doc, layers, page, tmp_skp, x, y, w, h)
      add_rect(doc, layers[:drawing], page, x, y, w, h,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: COLOR_WHITE)
      add_rect(doc, layers[:drawing], page, x, y, w, 6.5,
               stroke_color: COLOR_BORDER, stroke_width: 0.5, fill_color: COLOR_HEADER_BG)
      add_anchored_text(doc, layers[:annot], page, 'Общий 3D-вид изделия (SketchUp)', x + 2.5, y + 3.25,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.5, bold: true, color: COLOR_INK)

      if tmp_skp && File.exist?(tmp_skp)
        begin
          vp_x = x + 1.5
          vp_y = y + 7.5
          vp_w = w - 3.0
          vp_h = h - 9.0
          vp_bounds = bounds2d(vp_x, vp_y, vp_w, vp_h)
          skp_model = Layout::SketchUpModel.new(tmp_skp, vp_bounds)
          doc.add_entity(skp_model, layers[:model], page)
          begin
            skp_model.render_mode = Layout::SketchUpModel::VECTOR_RENDER
          rescue StandardError
            skp_model.render_mode = Layout::SketchUpModel::HYBRID_RENDER rescue nil
          end
          begin
            skp_model.perspective = false
          rescue StandardError => e
            puts "LayOut perspective warning: #{e.message}"
          end
          begin
            skp_model.view = Layout::SketchUpModel::ISO_VIEW
          rescue StandardError => e
            puts "LayOut ISO_VIEW warning: #{e.message}"
          end
          begin
            skp_model.display_background = false
          rescue StandardError => e
            puts "LayOut display_background warning: #{e.message}"
          end
          skp_model.preserve_scale_on_resize = false if skp_model.respond_to?(:preserve_scale_on_resize=)
          skp_model.render if skp_model.render_needed?

          fit_3d_viewport_to_bounds(skp_model, vp_bounds)

          skp_model.render if skp_model.render_needed?
          @has_3d_view = true
          return
        rescue StandardError => error
          @view_3d_warning = "SketchUpModel render failed: #{error.class}: #{error.message}"
          puts "SketchUp Link LayOut export could not render 3D model viewport: #{@view_3d_warning}"
        end
      end

      add_anchored_text(doc, layers[:annot], page, "3D-вид недоступен\n(загрузите проект в SketchUp)",
                        x + w / 2.0, y + 7.0 + (h - 7.0) / 2.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER,
                        size: 8.0, bold: false, color: COLOR_MUTED, align: Layout::Style::ALIGN_CENTER)
    end

    # Projects the 3D bounding-box corners into paper space, scales & centers the viewport
    # via Transformation2d so the furniture assembly fills ~78% of vp_bounds, and applies
    # a Rectangle clip mask matching vp_bounds.
    def fit_3d_viewport_to_bounds(skp_model, vp_bounds)
      return unless @snapshot_corners && @snapshot_corners.length == 8
      return unless skp_model.respond_to?(:model_to_paper_point)

      pts = @snapshot_corners.map { |c| skp_model.model_to_paper_point(c) }.compact
      return if pts.empty?

      xs = pts.map(&:x)
      ys = pts.map(&:y)
      min_x, max_x = xs.min, xs.max
      min_y, max_y = ys.min, ys.max
      cur_w = max_x - min_x
      cur_h = max_y - min_y
      return if cur_w <= 1e-4 || cur_h <= 1e-4

      vx = vp_bounds.upper_left.x
      vy = vp_bounds.upper_left.y
      vw = vp_bounds.width
      vh = vp_bounds.height

      fill_ratio = 0.72
      k = [(vw * fill_ratio) / cur_w, (vh * fill_ratio) / cur_h].min
      k = [[k, 0.25].max, 15.0].min

      # Step 1: Scale viewport so the 3D assembly reaches the target fill ratio.
      skp_model.preserve_scale_on_resize = false if skp_model.respond_to?(:preserve_scale_on_resize=)
      skp_model.transform!(Geom::Transformation2d.scaling(k))
      skp_model.render if skp_model.render_needed?

      # Step 2: Re-project the 3D corners after scaling to get the exact paper center,
      # then translate so the assembly lands dead-center inside vp_bounds.
      pts2 = @snapshot_corners.map { |c| skp_model.model_to_paper_point(c) }.compact
      unless pts2.empty?
        xs2 = pts2.map(&:x)
        ys2 = pts2.map(&:y)
        cx2 = (xs2.min + xs2.max) / 2.0
        cy2 = (ys2.min + ys2.max) / 2.0
        dx = (vx + vw / 2.0) - cx2
        dy = (vy + vh / 2.0) - cy2
        skp_model.transform!(Geom::Transformation2d.translation(Geom::Vector2d.new(dx, dy)))
      end

      # Step 3: Clip cleanly to the viewport frame.
      skp_model.clip_mask = Layout::Rectangle.new(vp_bounds) if skp_model.respond_to?(:clip_mask=)
    rescue StandardError => error
      @view_3d_warning = "3D viewport auto-fit warning: #{error.class}: #{error.message}"
      puts "SketchUp Link LayOut #{@view_3d_warning}"
    end

    def draw_project_summary_card(doc, layers, page, x, y, w, h)
      add_rect(doc, layers[:drawing], page, x, y, w, h,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: COLOR_PANEL_BG)
      add_rect(doc, layers[:drawing], page, x, y, w, 6.5,
               stroke_color: COLOR_BORDER, stroke_width: 0.5, fill_color: COLOR_HEADER_BG)
      add_anchored_text(doc, layers[:annot], page, 'Сводка и условные обозначения', x + 2.5, y + 3.25,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.5, bold: true, color: COLOR_INK)

      total_panels = @summary['total_panel_count'].to_i
      unique_panels = @summary['unique_panel_count'].to_i
      total_holes = @summary['total_hole_count'].to_i
      total_area = format_num(@summary['total_area_sqm'] || 0)
      edges = @summary['edge_totals'] || []
      edge_line = if edges.empty?
                    'Без кромки'
                  else
                    edges.map { |e| "#{format_num(e['thickness_mm'])} мм — #{format_num(e['total_meters'])} м" }.join('; ')
                  end

      lines = [
        "Всего деталей: #{total_panels} шт.  (уникальных позиций: #{unique_panels})",
        "Площадь деталей: #{total_area} м²",
        "Отверстий присадки (всего): #{total_holes} шт.",
        "Кромка: #{edge_line}"
      ]

      cur_y = y + 10.5
      lines.each do |line|
        add_anchored_text(doc, layers[:annot], page, line, x + 3.0, cur_y,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 7.5, bold: false, color: COLOR_INK)
        cur_y += 5.4
      end

      # Divider line
      add_line(doc, layers[:drawing], page, x + 2.5, y + 34.5, x + w - 2.5, y + 34.5,
               stroke_color: COLOR_GRID, stroke_width: 0.5)

      # Edge banding color legend
      add_anchored_text(doc, layers[:annot], page, 'Кромка:', x + 3.0, y + 40.5,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.0, bold: true, color: COLOR_MUTED)
      [
        [COLOR_EDGE_THIN, '≤0,6 мм', 21.0],
        [COLOR_EDGE_MED, '≤1,2 мм', 49.0],
        [COLOR_EDGE_THICK, '>1,2 мм', 77.0]
      ].each do |color, label, offset_x|
        add_rect(doc, layers[:drawing], page, x + offset_x, y + 39.2, 5.5, 2.6,
                 stroke_color: color, stroke_width: 0.5, fill_color: color)
        add_anchored_text(doc, layers[:annot], page, label, x + offset_x + 7.0, y + 40.5,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 7.0, color: COLOR_INK)
      end

      # Drilling face color legend
      add_anchored_text(doc, layers[:annot], page, 'Отв.:', x + 3.0, y + 49.5,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.0, bold: true, color: COLOR_MUTED)
      [
        [COLOR_FACE5_STROKE, COLOR_FACE5_FILL, 'Верх (5)', 21.0],
        [COLOR_FACE6_STROKE, COLOR_FACE6_FILL, 'Низ (6)', 50.0],
        [COLOR_EDGE_HOLE_STROKE, COLOR_EDGE_HOLE_FILL, 'Торцы (1–4)', 76.0]
      ].each do |stroke, fill, label, offset_x|
        add_circle(doc, layers[:drilling], page, x + offset_x + 2.0, y + 49.5, 1.8,
                   stroke_color: stroke, stroke_width: 0.8, fill_color: fill)
        add_anchored_text(doc, layers[:annot], page, label, x + offset_x + 5.5, y + 49.5,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 7.0, color: COLOR_INK)
      end

      add_anchored_text(doc, layers[:annot], page, 'Одинаковые детали сгруппированы с указанием количества.',
                        x + 3.0, y + 56.5,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 6.5, color: COLOR_MUTED)
    end

    def spec_pages_plan
      @spec_pages_plan ||= build_spec_pages_plan
    end

    def spec_table_col_widths(table_w)
      scale_w = table_w.to_f / SPEC_TABLE_BASE_WIDTHS.sum
      SPEC_TABLE_BASE_WIDTHS.map { |cw| cw * scale_w }
    end

    def prepare_spec_row(panel, col_widths)
      container_usable_w = [col_widths[1] - SPEC_CELL_H_PAD_MM, 8.0].max
      edge_usable_w = [col_widths[4] - SPEC_CELL_H_PAD_MM, 8.0].max

      containers = format_container_names_multiline(panel['container_names'], container_usable_w,
                                                    font_size_pt: SPEC_CELL_FONT_SIZE)
      size_str = "#{format_num(panel['width_mm'])}×#{format_num(panel['height_mm'])}×#{format_num(panel['thickness_mm'])}"
      cut_str = "#{format_num(panel['cut_width_mm'])}×#{format_num(panel['cut_height_mm'])}"
      edge_str = wrap_text(panel['edge_summary'] || '—', edge_usable_w, font_size_pt: SPEC_CELL_FONT_SIZE)
      holes_str = (panel['holes'] || []).length.to_s
      qty_str = "#{panel['quantity']} шт."

      values = [panel['code'].to_s, containers, size_str, cut_str, edge_str, holes_str, qty_str]
      max_lines = values.map { |v| v.to_s.empty? ? 1 : v.to_s.count("\n") + 1 }.max || 1
      row_h = [SPEC_MIN_ROW_H_MM, SPEC_ROW_PAD_MM + max_lines * SPEC_ROW_LINE_H_MM].max

      { panel: panel, values: values, height: row_h, line_count: max_lines }
    end

    def build_spec_pages_plan
      avail_h = SPEC_MAX_H_MM - SPEC_HEADER_H_MM
      if @unique_panels.empty?
        return [{ width: SPEC_PAGE1_W_MM, col_widths: spec_table_col_widths(SPEC_PAGE1_W_MM), rows: [] }]
      end

      pages = []
      current_width = SPEC_PAGE1_W_MM
      current_col_widths = spec_table_col_widths(current_width)
      current_rows = []
      used_h = 0.0

      @unique_panels.each do |panel|
        row = prepare_spec_row(panel, current_col_widths)

        if !current_rows.empty? && (used_h + row[:height] > avail_h)
          pages << { width: current_width, col_widths: current_col_widths, rows: current_rows }
          current_width = SPEC_CONT_W_MM
          current_col_widths = spec_table_col_widths(current_width)
          current_rows = []
          used_h = 0.0
          row = prepare_spec_row(panel, current_col_widths)
        end

        row[:height] = [row[:height], avail_h].min
        current_rows << row
        used_h += row[:height]
      end

      pages << { width: current_width, col_widths: current_col_widths, rows: current_rows } unless current_rows.empty?
      pages
    end

    def draw_spec_table(doc, layers, page, plan, x, y)
      headers = SPEC_TABLE_HEADERS
      col_widths = plan[:col_widths]
      rows = plan[:rows]
      w = plan[:width]

      rows_count = rows.length + 1
      header_h = SPEC_HEADER_H_MM
      total_h = header_h + rows.sum { |r| r[:height] }

      table = Layout::Table.new(bounds2d(x, y, w, total_h), rows_count, headers.length)
      col_widths.each_with_index { |cw, ci| table.get_column(ci).width = mm(cw) }
      table.get_row(0).height = mm(header_h)
      rows.each_with_index { |r, idx| table.get_row(idx + 1).height = mm(r[:height]) }

      apply_table_grid_styles(table, rows_count, headers.length)

      headers.each_with_index do |header, ci|
        align = (ci == 1 || ci == 4) ? Layout::Style::ALIGN_LEFT : Layout::Style::ALIGN_CENTER
        set_table_cell(table, 0, ci, header, size: 7.0, bold: true, color: COLOR_INK,
                       align: align, bg_color: COLOR_TABLE_HEADER_BG)
      end

      rows.each_with_index do |row, idx|
        row_idx = idx + 1
        bg = idx.odd? ? COLOR_PANEL_BG : COLOR_WHITE
        row[:values].each_with_index do |val, ci|
          align = case ci
                  when 1, 4 then Layout::Style::ALIGN_LEFT
                  else Layout::Style::ALIGN_CENTER
                  end
          is_bold = (ci == 0 || ci == 6)
          set_table_cell(table, row_idx, ci, val, size: SPEC_CELL_FONT_SIZE, bold: is_bold, color: COLOR_INK,
                         align: align, bg_color: bg)
        end
      end

      table.get_row(0).height = mm(header_h)
      rows.each_with_index do |r, idx|
        row_obj = table.get_row(idx + 1)
        row_obj.height = mm(r[:height]) if row_obj.height < mm(r[:height])
      end

      doc.add_entity(table, layers[:annot], page)
    end

    # --- Procurement Sheet (Ведомость материалов и фурнитуры) ------------------

    def procurement_data
      @procurement_data ||= build_procurement_data
    end

    def procurement_pages_plan
      @procurement_pages_plan ||= build_procurement_pages_plan
    end

    def build_procurement_data
      cam_holes = 0
      cam_dia = 15.0
      edge_bore_holes = 0
      edge_bore_dia = 8.0
      bolt_holes = 0
      bolt_dia = 5.0

      dowels_by_dia = {}
      sys32_count = 0
      sys32_dias = []
      custom_by_key = {}
      drills_by_dia = {}

      edges_by_key = {}
      sheets_by_thickness = {}

      @unique_panels.each do |panel|
        qty = [panel['quantity'].to_i, 1].max
        w_mm = panel['width_mm'].to_f
        h_mm = panel['height_mm'].to_f
        t_mm = panel['thickness_mm'].to_f.round(2)

        sheet = (sheets_by_thickness[t_mm] ||= { area_sqm: 0.0, panel_count: 0 })
        sheet[:area_sqm] += (w_mm * h_mm / 1_000_000.0) * qty
        sheet[:panel_count] += qty

        [
          [panel['edge1_mm'], w_mm],
          [panel['edge2_mm'], w_mm],
          [panel['edge3_mm'], h_mm],
          [panel['edge4_mm'], h_mm]
        ].each do |edge_val, span_mm|
          next unless edge_val && edge_val.to_f > 0 && span_mm > 0

          et = edge_val.to_f.round(2)
          entry = (edges_by_key[[et, t_mm]] ||= { length_mm: 0.0, edge_count: 0 })
          entry[:length_mm] += span_mm * qty
          entry[:edge_count] += qty
        end

        (panel['holes'] || []).each do |hole|
          kind = hole['kind'].to_s.strip.downcase
          dia = hole['diameter_mm'].to_f.round(2)
          depth = hole['depth_mm'].to_f.round(2)
          face = hole['face_number'].to_i
          is_edge = (1..4).include?(face)

          drills_by_dia[dia] = (drills_by_dia[dia] || 0) + qty if dia > 0

          case kind
          when 'rastex_cam', 'rastex'
            cam_holes += qty
            cam_dia = dia if dia > 0
          when 'rastex_edge'
            edge_bore_holes += qty
            edge_bore_dia = dia if dia > 0
          when 'rastex_bolt'
            bolt_holes += qty
            bolt_dia = dia if dia > 0
          when 'dowel'
            d_key = dia > 0 ? dia : 8.0
            d_info = (dowels_by_dia[d_key] ||= { edge_count: 0, face_count: 0, max_edge_depth: 0.0, max_face_depth: 0.0 })
            if is_edge
              d_info[:edge_count] += qty
              d_info[:max_edge_depth] = [d_info[:max_edge_depth], depth].max
            else
              d_info[:face_count] += qty
              d_info[:max_face_depth] = [d_info[:max_face_depth], depth].max
            end
          when 'system32'
            sys32_count += qty
            sys32_dias << dia if dia > 0
          else
            c_key = [dia, depth]
            custom_by_key[c_key] = (custom_by_key[c_key] || 0) + qty
          end
        end
      end

      items = []

      # 1. Fasteners & hardware (Крепёж)
      if cam_holes > 0 || edge_bore_holes > 0
        net = cam_holes > 0 ? cam_holes : edge_bore_holes
        buy = hardware_buy_qty(net)
        note = if cam_holes > 0 && edge_bore_holes > 0 && cam_holes == edge_bore_holes
                 "чашек Ø#{format_num(cam_dia)}: #{cam_holes}, торц. ввод Ø#{format_num(edge_bore_dia)}: #{edge_bore_holes}"
               elsif cam_holes > 0 && edge_bore_holes > 0
                 "чашек: #{cam_holes}, торц. ввод: #{edge_bore_holes} (проверьте парность)"
               elsif cam_holes > 0
                 "по отв. под чашку Ø#{format_num(cam_dia)}: #{cam_holes}"
               else
                 "по торцевым вводам Ø#{format_num(edge_bore_dia)}: #{edge_bore_holes}"
               end
        items << {
          category: 'Крепёж',
          name: "Эксцентрик (чашка) Hettich Rastex 15 (Ø#{format_num(cam_dia)} мм)",
          unit: 'шт.',
          net: net.to_s,
          buy: buy.to_s,
          note: note
        }
      end

      if bolt_holes > 0 || cam_holes > 0 || edge_bore_holes > 0
        net = if bolt_holes > 0
                bolt_holes
              elsif cam_holes > 0
                cam_holes
              else
                edge_bore_holes
              end
        buy = hardware_buy_qty(net)
        note = if bolt_holes > 0 && cam_holes > 0 && bolt_holes != cam_holes
                 "отв. под шток: #{bolt_holes}, чашек: #{cam_holes} (проверьте парность)"
               elsif bolt_holes > 0
                 "дюбель DU 321 (отв. под шток Ø#{format_num(bolt_dia)}: #{bolt_holes})"
               else
                 "по числу чашек Rastex (отв. под шток в выборке: 0)"
               end
        items << {
          category: 'Крепёж',
          name: "Шток (дюбель) Hettich Rastex 15 (под Ø#{format_num(bolt_dia)} мм)",
          unit: 'шт.',
          net: net.to_s,
          buy: buy.to_s,
          note: note
        }
      end

      dowels_by_dia.keys.sort.each do |dia|
        info = dowels_by_dia[dia]
        net = [info[:edge_count], info[:face_count]].max
        next if net <= 0

        buy = hardware_buy_qty(net)
        rec_len = recommended_dowel_length_mm(info[:max_edge_depth], info[:max_face_depth])
        name = rec_len ? "Шкант деревянный Ø#{format_num(dia)}×#{rec_len} мм" : "Шкант деревянный Ø#{format_num(dia)} мм"
        note = if info[:edge_count] > 0 && info[:face_count] > 0
                 base = "отв. торец: #{info[:edge_count]}, пласть: #{info[:face_count]} (гл. #{format_num(info[:max_edge_depth])}+#{format_num(info[:max_face_depth])} мм)"
                 info[:edge_count] != info[:face_count] ? "#{base} — проверьте парность" : base
               elsif info[:edge_count] > 0
                 "по торцевым отв.: #{info[:edge_count]} (гл. #{format_num(info[:max_edge_depth])} мм)"
               else
                 "по пластевым отв.: #{info[:face_count]} (гл. #{format_num(info[:max_face_depth])} мм)"
               end
        items << {
          category: 'Крепёж',
          name: name,
          unit: 'шт.',
          net: net.to_s,
          buy: buy.to_s,
          note: note
        }
      end

      # 2. Edge banding (Кромка)
      edges_by_key.keys.sort.each do |edge_t, panel_t|
        info = edges_by_key[[edge_t, panel_t]]
        meters = (info[:length_mm] / 1000.0).round(2)
        next if meters <= 0

        buy_meters = [(meters * 1.15).ceil, 1].max
        band_w = recommended_edge_band_width_mm(panel_t)
        items << {
          category: 'Кромка',
          name: "Кромка ПВХ #{format_num(edge_t)} мм (плита #{format_num(panel_t)} мм, шир. #{band_w} мм)",
          unit: 'м',
          net: format_num(meters),
          buy: buy_meters.to_s,
          note: "запас +15% с округлением вверх (#{info[:edge_count]} #{plural_ru(info[:edge_count], 'торец', 'торца', 'торцов')})"
        }
      end

      # 3. Sheet material (Плита)
      sheets_by_thickness.keys.sort.each do |panel_t|
        info = sheets_by_thickness[panel_t]
        area = info[:area_sqm].round(2)
        buy_area = (area * 1.15).round(2)
        sheets = [(buy_area / STANDARD_SHEET_AREA_SQM).ceil, 1].max
        items << {
          category: 'Плита',
          name: "Плитный материал (ЛДСП / МДФ) #{format_num(panel_t)} мм",
          unit: 'м²',
          net: format_num(area),
          buy: format_num(buy_area),
          note: "#{info[:panel_count]} #{plural_ru(info[:panel_count], 'деталь', 'детали', 'деталей')}, +15% раскрой (~#{sheets} #{plural_ru(sheets, 'лист', 'листа', 'листов')} 2800×2070)"
        }
      end

      notes = [
        'Расчёт «К закупке»: крепёж и шканты +10% (мин. +2 шт.), кромка +15% вверх до целого метра, плита +15% на раскрой.'
      ]

      if sys32_count > 0
        dias_label = sys32_dias.uniq.sort.map { |d| "Ø#{format_num(d)} мм" }.join(', ')
        dias_label = 'Ø5 мм' if dias_label.empty?
        notes << "Перфорация «Система 32» (#{dias_label}): #{sys32_count} отв. — полкодержатели докупаются по числу съёмных полок (4 шт. на полку)."
      end

      unless custom_by_key.empty?
        custom_parts = custom_by_key.keys.sort.map do |dia, depth|
          "Ø#{format_num(dia)}×#{format_num(depth)} мм — #{custom_by_key[[dia, depth]]} отв."
        end
        notes << "Прочие отверстия (без автоподбора крепежа): #{custom_parts.join('; ')}."
      end

      unless drills_by_dia.empty?
        drills_parts = drills_by_dia.keys.sort.map do |dia|
          "Ø#{format_num(dia)} мм (#{drills_by_dia[dia]} отв.)"
        end
        notes << "Необходимые свёрла по всему изделию: #{drills_parts.join(', ')}."
      end

      { items: items, notes: notes }
    end

    def hardware_buy_qty(net)
      return 0 if net <= 0

      net + [2, (net * 0.10).ceil].max
    end

    def recommended_dowel_length_mm(edge_depth, face_depth)
      return nil unless edge_depth > 0 && face_depth > 0

      max_len = edge_depth + face_depth - 2.0
      [25, 30, 35, 40, 45, 50].select { |len| len <= max_len }.last
    end

    def recommended_edge_band_width_mm(panel_thickness_mm)
      t = panel_thickness_mm.to_f
      if t <= 16.0
        '19'
      elsif t <= 19.0
        '22'
      elsif t <= 22.0
        '26'
      elsif t <= 26.0
        '28'
      elsif t <= 32.0
        '35'
      else
        format_num(t + 3.0)
      end
    end

    def plural_ru(count, form1, form2, form5)
      n = count.to_i.abs % 100
      n1 = n % 10
      return form5 if n >= 11 && n <= 19
      return form1 if n1 == 1
      return form2 if n1 >= 2 && n1 <= 4

      form5
    end

    def procurement_notes_layout(notes, card_w)
      usable_w = [card_w - 6.0, 40.0].max
      display_lines = []
      rel_y = 10.0

      notes.each_with_index do |note, idx|
        rel_y += 4.6 if idx > 0
        wrapped = wrap_text("• #{note}", usable_w, font_size_pt: 7.0).split("\n")
        wrapped.each_with_index do |line_text, l_idx|
          rel_y += 3.7 if l_idx > 0
          display_lines << { text: line_text, rel_y: rel_y, indent: (l_idx > 0 ? 2.5 : 0.0) }
        end
      end

      height = [20.0, rel_y + 3.5].max
      { lines: display_lines, height: height }
    end

    def prepare_procurement_row(item, index)
      name_w = [PROC_TABLE_WIDTHS[2] - PROC_CELL_H_PAD_MM, 12.0].max
      note_w = [PROC_TABLE_WIDTHS[6] - PROC_CELL_H_PAD_MM, 12.0].max

      name_wrapped = wrap_text(item[:name], name_w, font_size_pt: PROC_CELL_FONT_SIZE)
      note_wrapped = wrap_text(item[:note], note_w, font_size_pt: PROC_CELL_FONT_SIZE)

      values = [
        index.to_s,
        item[:category].to_s,
        name_wrapped,
        item[:unit].to_s,
        item[:net].to_s,
        item[:buy].to_s,
        note_wrapped
      ]
      max_lines = values.map { |v| v.empty? ? 1 : v.count("\n") + 1 }.max || 1
      row_h = [PROC_MIN_ROW_H_MM, PROC_ROW_PAD_MM + max_lines * PROC_ROW_LINE_H_MM].max

      { values: values, height: row_h }
    end

    def build_procurement_pages_plan
      data = procurement_data
      notes_layout = procurement_notes_layout(data[:notes], PROC_TABLE_W_MM)
      rows = data[:items].each_with_index.map { |item, idx| prepare_procurement_row(item, idx + 1) }

      avail_h = PROC_MAX_H_MM - PROC_HEADER_H_MM
      return [{ rows: [], notes_layout: notes_layout }] if rows.empty?

      pages = []
      current_rows = []
      used_h = 0.0

      rows.each do |row|
        if !current_rows.empty? && (used_h + row[:height] > avail_h)
          pages << { rows: current_rows, notes_layout: nil }
          current_rows = []
          used_h = 0.0
        end

        row[:height] = [row[:height], avail_h].min
        current_rows << row
        used_h += row[:height]
      end

      if used_h + PROC_NOTES_GAP_MM + notes_layout[:height] <= avail_h
        pages << { rows: current_rows, notes_layout: notes_layout }
      else
        pages << { rows: current_rows, notes_layout: nil }
        pages << { rows: [], notes_layout: notes_layout }
      end

      pages
    end

    def build_procurement_pages(doc, layers, start_page_num, total_pages)
      pages_plan = procurement_pages_plan
      page_num = start_page_num

      pages_plan.each_with_index do |plan, idx|
        tab_name = idx == 0 ? 'Ведомость закупки' : "Ведомость закупки (#{idx + 1})"
        page = doc.pages.add(tab_name)
        title = if idx == 0
                  "#{@spec['drawing_name']} — Ведомость материалов и фурнитуры"
                else
                  "#{@spec['drawing_name']} — Ведомость материалов и фурнитуры (продолж.)"
                end
        draw_page_frame(doc, layers, page, title: title, page_num: page_num, total_pages: total_pages)

        cur_y = 25.0
        unless plan[:rows].empty?
          table_h = draw_procurement_table(doc, layers, page, plan[:rows], 13.0, cur_y)
          cur_y += table_h + PROC_NOTES_GAP_MM
        end

        if plan[:notes_layout]
          draw_procurement_notes_card(doc, layers, page, plan[:notes_layout], 13.0, cur_y, PROC_TABLE_W_MM)
        end

        page_num += 1
      end

      page_num
    end

    def draw_procurement_table(doc, layers, page, rows, x, y)
      headers = PROC_TABLE_HEADERS
      col_widths = PROC_TABLE_WIDTHS
      rows_count = rows.length + 1
      header_h = PROC_HEADER_H_MM
      total_h = header_h + rows.sum { |r| r[:height] }

      table = Layout::Table.new(bounds2d(x, y, PROC_TABLE_W_MM, total_h), rows_count, headers.length)
      col_widths.each_with_index { |cw, ci| table.get_column(ci).width = mm(cw) }
      table.get_row(0).height = mm(header_h)
      rows.each_with_index { |r, idx| table.get_row(idx + 1).height = mm(r[:height]) }

      apply_table_grid_styles(table, rows_count, headers.length)

      headers.each_with_index do |header, ci|
        align = (ci == 1 || ci == 2 || ci == 6) ? Layout::Style::ALIGN_LEFT : Layout::Style::ALIGN_CENTER
        set_table_cell(table, 0, ci, header, size: 7.4, bold: true, color: COLOR_INK,
                       align: align, bg_color: COLOR_TABLE_HEADER_BG)
      end

      rows.each_with_index do |row, idx|
        row_idx = idx + 1
        bg = idx.odd? ? COLOR_PANEL_BG : COLOR_WHITE
        row[:values].each_with_index do |val, ci|
          align = case ci
                  when 1, 2, 6 then Layout::Style::ALIGN_LEFT
                  else Layout::Style::ALIGN_CENTER
                  end
          is_bold = (ci == 0 || ci == 5)
          cell_color = ci == 6 ? COLOR_MUTED : COLOR_INK
          set_table_cell(table, row_idx, ci, val, size: PROC_CELL_FONT_SIZE, bold: is_bold,
                         color: cell_color, align: align, bg_color: bg)
        end
      end

      table.get_row(0).height = mm(header_h)
      rows.each_with_index do |r, idx|
        row_obj = table.get_row(idx + 1)
        row_obj.height = mm(r[:height]) if row_obj.height < mm(r[:height])
      end

      doc.add_entity(table, layers[:annot], page)
      total_h
    end

    def draw_procurement_notes_card(doc, layers, page, notes_layout, x, y, w)
      h = notes_layout[:height]
      add_rect(doc, layers[:drawing], page, x, y, w, h,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: COLOR_PANEL_BG)
      add_rect(doc, layers[:drawing], page, x, y, w, 6.5,
               stroke_color: COLOR_BORDER, stroke_width: 0.5, fill_color: COLOR_HEADER_BG)
      add_anchored_text(doc, layers[:annot], page, 'Примечания по закупке и необходимый инструмент', x + 3.0, y + 3.25,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.5, bold: true, color: COLOR_INK)

      notes_layout[:lines].each do |line|
        add_anchored_text(doc, layers[:annot], page, line[:text], x + 3.0 + line[:indent], y + line[:rel_y],
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 7.0, bold: false, color: COLOR_INK)
      end
    end

    # --- Panel Pages: Individual Panel Drilling Maps ---------------------------

    def build_panel_pages(doc, layers, start_page_num, total_pages)
      page_num = start_page_num

      @unique_panels.each do |panel|
        code = panel['code']
        qty = panel['quantity'].to_i
        w_mm = panel['width_mm'].to_f
        h_mm = panel['height_mm'].to_f
        t_mm = panel['thickness_mm'].to_f
        holes = panel['holes'] || []

        page = doc.pages.add("#{code} (#{format_num(w_mm)}x#{format_num(h_mm)}) ×#{qty}")
        header_title = "#{code}  ·  #{format_num(w_mm)} × #{format_num(h_mm)} × #{format_num(t_mm)} мм  (распил #{format_num(panel['cut_width_mm'])} × #{format_num(panel['cut_height_mm'])} мм)"
        draw_page_frame(doc, layers, page,
                        title: header_title,
                        page_num: page_num,
                        total_pages: total_pages,
                        badge_text: "Кол-во: #{qty} шт.")

        scale_denom = draw_panel_orthographic_map(doc, layers, page, panel, 13.0, 25.0, 175.0, 172.0)

        first_page_cap = holes_first_page_for(panel)
        first_holes = holes.first(first_page_cap)
        card_h = draw_panel_info_card(doc, layers, page, panel, scale_denom, 192.0, 25.0, PANEL_INFO_CARD_W_MM)
        holes_y = 25.0 + card_h + PANEL_CARD_HOLES_GAP_MM
        holes_max_h = [25.0 + PANEL_RIGHT_COL_MAX_H_MM - holes_y, 20.0].max
        draw_holes_table(doc, layers, page, first_holes, 192.0, holes_y, PANEL_INFO_CARD_W_MM, holes_max_h,
                         empty_message: 'Присадка отсутствует (0 отверстий)',
                         truncated_note: holes.length > first_page_cap)

        page_num += 1

        # Overflow hole table continuation pages if a panel has more holes than fit on page 1
        if holes.length > first_page_cap
          remaining = holes[first_page_cap..]
          remaining.each_slice(HOLES_ROWS_CONT_PAGE).with_index do |chunk, c_idx|
            cont_page = doc.pages.add("#{code} отв. (#{c_idx + 2})")
            draw_page_frame(doc, layers, cont_page,
                            title: "#{code} — Таблица отверстий (продолжение #{c_idx + 2})",
                            page_num: page_num,
                            total_pages: total_pages,
                            badge_text: "Кол-во: #{qty} шт.")
            draw_holes_table(doc, layers, cont_page, chunk, 13.0, 25.0, 271.0, 172.0,
                             empty_message: '', truncated_note: false)
            page_num += 1
          end
        end
      end

      page_num
    end

    # Draws the main flat face view (5: Верх / 6: Низ), 4 unfolded edge strips (Ш1, Ш2, В1, В2),
    # edge banding indicators, marking lines, hole circles with crosshairs and index callouts,
    # and overall dimensions. Returns the integer/float scale denominator (e.g. 5 for 1:5).
    def draw_panel_orthographic_map(doc, layers, page, panel, zx, zy, zw, zh)
      w_mm = panel['width_mm'].to_f
      h_mm = panel['height_mm'].to_f
      t_mm = panel['thickness_mm'].to_f
      base_w = (panel['base_w_face'] || 3).to_i
      base_h = (panel['base_h_face'] || 1).to_i
      base_t = (panel['base_t_face'] || 6).to_i
      holes = panel['holes'] || []
      lines = panel['lines'] || []

      # Subtle border around the entire drawing zone
      add_rect(doc, layers[:drawing], page, zx, zy, zw, zh,
               stroke_color: COLOR_GRID, stroke_width: 0.4, fill_color: COLOR_WHITE)

      strip_t = 9.0
      strip_gap = 4.5
      dim_pad = 13.5
      total_pad = strip_t + strip_gap + dim_pad

      avail_w = zw - 2.0 * total_pad
      avail_h = zh - 2.0 * total_pad
      raw_scale = [avail_w / [w_mm, 1.0].max, avail_h / [h_mm, 1.0].max].min
      raw_denom = 1.0 / [raw_scale, 0.001].max
      scale_denom = NICE_SCALES.find { |s| s >= raw_denom } || raw_denom.ceil.to_f
      scale = 1.0 / scale_denom

      pw = w_mm * scale
      ph = h_mm * scale
      px = zx + (zw - pw) / 2.0
      py = zy + (zh - ph) / 2.0

      # 1. Main flat face background
      add_rect(doc, layers[:drawing], page, px, py, pw, ph,
               stroke_color: COLOR_INK, stroke_width: 1.0, fill_color: COLOR_PANEL_BG)

      # 2. Edge banding highlight strokes along the perimeter of the main flat face
      draw_edge_band_stroke(doc, layers[:drawing], page, panel['edge1_mm'], px, py + ph, px + pw, py + ph) # Ш1 bottom
      draw_edge_band_stroke(doc, layers[:drawing], page, panel['edge2_mm'], px, py, px + pw, py)           # Ш2 top
      draw_edge_band_stroke(doc, layers[:drawing], page, panel['edge3_mm'], px, py, px, py + ph)           # В1 left
      draw_edge_band_stroke(doc, layers[:drawing], page, panel['edge4_mm'], px + pw, py, px + pw, py + ph) # В2 right

      x_paper = ->(u_mm) { base_w == 4 ? (px + (w_mm - u_mm.to_f) * scale) : (px + u_mm.to_f * scale) }
      y_paper = ->(v_mm) { base_h == 2 ? (py + v_mm.to_f * scale) : (py + (h_mm - v_mm.to_f) * scale) }

      # 3. Coordinate origin marker (0,0) at the panel's active base corner (base_w / base_h)
      origin_x = base_w == 4 ? (px + pw) : px
      origin_y = base_h == 2 ? py : (py + ph)
      u_dir = base_w == 4 ? -1.0 : 1.0
      v_dir = base_h == 2 ? 1.0 : -1.0
      axis_len = [11.0, pw * 0.25, ph * 0.25].min
      axis_len = [axis_len, 5.0].max
      add_line(doc, layers[:annot], page, origin_x, origin_y, origin_x + u_dir * axis_len, origin_y,
               stroke_color: COLOR_AXIS, stroke_width: 0.9)
      add_line(doc, layers[:annot], page, origin_x, origin_y, origin_x, origin_y + v_dir * axis_len,
               stroke_color: COLOR_AXIS, stroke_width: 0.9)
      add_circle(doc, layers[:annot], page, origin_x, origin_y, 0.9,
                 stroke_color: COLOR_AXIS, stroke_width: 0.6, fill_color: COLOR_AXIS)
      u_lbl_anchor = u_dir > 0 ? Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT : Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT
      v_lbl_anchor = v_dir < 0 ? Layout::FormattedText::ANCHOR_TYPE_BOTTOM_LEFT : Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT
      add_anchored_text(doc, layers[:annot], page, 'U',
                        origin_x + u_dir * (axis_len + 1.5), origin_y + (v_dir < 0 ? -1.5 : 1.5),
                        anchor: u_lbl_anchor, size: 6.5, bold: true, color: COLOR_AXIS)
      add_anchored_text(doc, layers[:annot], page, 'V',
                        origin_x + (u_dir > 0 ? 1.8 : -4.2), origin_y + v_dir * (axis_len + 1.0),
                        anchor: v_lbl_anchor, size: 6.5, bold: true, color: COLOR_AXIS)

      # 3.5. Flat-face through-cutouts (faces 5 & 6: fillets, edge notches, interior slots/circles)
      flat_cutouts = (panel['cutouts'] || []).select { |c| c['face_number'] == 5 || c['face_number'] == 6 }
      draw_flat_cutouts(doc, layers[:drilling], page, flat_cutouts, w_mm, h_mm, scale, x_paper, y_paper) unless flat_cutouts.empty?

      # 4. Flat-face drilling lines and holes (faces 5 & 6)
      flat_holes = holes.select { |h| h['face_number'] == 5 || h['face_number'] == 6 }
      has_face5 = flat_holes.any? { |h| h['face_number'] == 5 }
      has_face6 = flat_holes.any? { |h| h['face_number'] == 6 }
      both_flat = has_face5 && has_face6

      face_banner = if both_flat
                      'Пласти: 5 (Верх, сплош.) и 6 (Низ, пунктир)'
                    elsif has_face5
                      'Пласть: Грань 5 — Верх (+Z)'
                    elsif has_face6
                      'Пласть: Грань 6 — Низ (-Z)'
                    else
                      'Пласть: без присадки'
                    end
      add_anchored_text(doc, layers[:annot], page, face_banner, zx + 3.0, zy + 3.5,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.0, bold: true, color: COLOR_MUTED)
      draw_drill_diameter_legend(doc, layers, page, holes, scale, zx, zy, zw)

      lines.select { |l| l['face_number'] == 5 || l['face_number'] == 6 }.each do |l|
        x1 = x_paper.call(l['start_u_mm'])
        y1 = y_paper.call(l['start_v_mm'])
        x2 = x_paper.call(l['end_u_mm'])
        y2 = y_paper.call(l['end_v_mm'])
        add_line(doc, layers[:drilling], page, x1, y1, x2, y2,
                 stroke_color: COLOR_GUIDE, stroke_width: 0.45,
                 pattern: Layout::Style::STROKE_PATTERN_DASH)
      end

      placed_labels = []
      flat_hole_geoms = flat_holes.map do |h|
        cx = x_paper.call(h['u_mm'])
        cy = y_paper.call(h['v_mm'])
        dia = h['diameter_mm'].to_f
        r_paper = hole_paper_radius(dia, scale)
        { hole: h, cx: cx, cy: cy, dia: dia, r: r_paper }
      end
      panel_bounds = { min_x: px, min_y: py, max_x: px + pw, max_y: py + ph }

      flat_hole_geoms.each do |g|
        h = g[:hole]
        cx = g[:cx]
        cy = g[:cy]
        dia = g[:dia]
        r_paper = g[:r]
        is_f5 = h['face_number'] == 5
        stroke = is_f5 ? COLOR_FACE5_STROKE : COLOR_FACE6_STROKE
        fill = is_f5 ? COLOR_FACE5_FILL : COLOR_FACE6_FILL
        pattern = (!is_f5 && both_flat) ? Layout::Style::STROKE_PATTERN_DASH : Layout::Style::STROKE_PATTERN_SOLID
        stroke_w = hole_stroke_width(dia)

        add_circle(doc, layers[:drilling], page, cx, cy, r_paper,
                   stroke_color: stroke, stroke_width: stroke_w, fill_color: fill, pattern: pattern)
        if dia >= 14.0
          add_circle(doc, layers[:drilling], page, cx, cy, r_paper * 0.55,
                     stroke_color: stroke, stroke_width: 0.45, fill_color: nil)
        end
        cross_arm = r_paper + [0.45 + r_paper * 0.08, 0.75].min
        draw_crosshair(doc, layers[:drilling], page, cx, cy, cross_arm, stroke)

        draw_hole_callout(doc, layers[:annot], page, h['index'].to_s, cx, cy, r_paper, stroke, placed_labels,
                          all_holes: flat_hole_geoms, bounds: panel_bounds)
      end

      # 5. Four unfolded edge strips (Развёртка торцов: 1:Ш1, 2:Ш2, 3:В1, 4:В2)
      draw_horizontal_edge_strip(doc, layers, page,
                                 face_number: 1, code: base_h == 1 ? '1: Ш1 [база]' : '1: Ш1', edge_mm: panel['edge1_mm'],
                                 sx: px, sy: py + ph + strip_gap, sw: pw, sh: strip_t,
                                 span_mm: w_mm, t_mm: t_mm, scale: scale,
                                 base_w: base_w, base_t: base_t,
                                 flip_v: true, # v=T near panel (top), v=0 outer (bottom)
                                 band_on_outer: :bottom,
                                 holes: holes.select { |h| h['face_number'] == 1 })

      draw_horizontal_edge_strip(doc, layers, page,
                                 face_number: 2, code: base_h == 2 ? '2: Ш2 [база]' : '2: Ш2', edge_mm: panel['edge2_mm'],
                                 sx: px, sy: py - strip_gap - strip_t, sw: pw, sh: strip_t,
                                 span_mm: w_mm, t_mm: t_mm, scale: scale,
                                 base_w: base_w, base_t: base_t,
                                 flip_v: false, # v=T near panel (bottom), v=0 outer (top)
                                 band_on_outer: :top,
                                 holes: holes.select { |h| h['face_number'] == 2 })

      draw_vertical_edge_strip(doc, layers, page,
                               face_number: 3, code: base_w == 3 ? '3: В1 [база]' : '3: В1', edge_mm: panel['edge3_mm'],
                               sx: px - strip_gap - strip_t, sy: py, sw: strip_t, sh: ph,
                               span_mm: h_mm, t_mm: t_mm, scale: scale,
                               base_h: base_h, base_t: base_t,
                               flip_v: false, # v=T near panel (right), v=0 outer (left)
                               band_on_outer: :left,
                               holes: holes.select { |h| h['face_number'] == 3 })

      draw_vertical_edge_strip(doc, layers, page,
                               face_number: 4, code: base_w == 4 ? '4: В2 [база]' : '4: В2', edge_mm: panel['edge4_mm'],
                               sx: px + pw + strip_gap, sy: py, sw: strip_t, sh: ph,
                               span_mm: h_mm, t_mm: t_mm, scale: scale,
                               base_h: base_h, base_t: base_t,
                               flip_v: true, # v=T near panel (left), v=0 outer (right)
                               band_on_outer: :right,
                               holes: holes.select { |h| h['face_number'] == 4 })

      # 6. Overall Width & Height dimension lines outside the unfolded strips
      dim_y = py + ph + strip_gap + strip_t + 6.5
      draw_horizontal_dimension(doc, layers[:annot], page, px, px + pw, dim_y,
                                py + ph + strip_gap + strip_t + 1.0, "#{format_num(w_mm)} мм")

      dim_x = px - strip_gap - strip_t - 6.5
      draw_vertical_dimension(doc, layers[:annot], page, py, py + ph, dim_x,
                              px - strip_gap - strip_t - 1.0, "#{format_num(h_mm)} мм")

      # 7. Helpful edge coordinate tick marks for distinct flat/edge hole U and V coordinates
      draw_coordinate_ticks(doc, layers[:annot], page, px, py, pw, ph, w_mm, h_mm, scale, base_w, base_h, holes)

      scale_denom
    end

    def draw_flat_cutouts(doc, layer, page, cutouts, w_mm, h_mm, scale, x_paper, y_paper)
      cutouts.each do |c|
        case c['kind']
        when 'fillet'
          r = c['radius_mm'].to_f
          next if r <= 0.1

          segs = 12
          arc_pts = case c['corner']
                    when 'u0_v0'
                      (0..segs).map { |i| a = 1.5 * Math::PI - 0.5 * Math::PI * i / segs; [r + r * Math.cos(a), r + r * Math.sin(a)] }
                    when 'u1_v0'
                      (0..segs).map { |i| a = -0.5 * Math::PI * i / segs; [w_mm - r + r * Math.cos(a), r + r * Math.sin(a)] }
                    when 'u1_v1'
                      (0..segs).map { |i| a = 0.5 * Math::PI - 0.5 * Math::PI * i / segs; [w_mm - r + r * Math.cos(a), h_mm - r + r * Math.sin(a)] }
                    when 'u0_v1'
                      (0..segs).map { |i| a = Math::PI - 0.5 * Math::PI * i / segs; [r + r * Math.cos(a), h_mm - r + r * Math.sin(a)] }
                    else
                      next
                    end
          (0...(arc_pts.length - 1)).each do |i|
            p1 = arc_pts[i]
            p2 = arc_pts[i + 1]
            add_line(doc, layer, page, x_paper.call(p1[0]), y_paper.call(p1[1]),
                     x_paper.call(p2[0]), y_paper.call(p2[1]),
                     stroke_color: COLOR_CUTOUT_STROKE, stroke_width: 0.9)
          end
        when 'rect'
          u0 = c['u_mm'].to_f
          v0 = c['v_mm'].to_f
          wu = c['width_u_mm'].to_f
          hv = c['height_v_mm'].to_f
          next if wu <= 0.1 || hv <= 0.1

          x1 = x_paper.call(u0)
          x2 = x_paper.call(u0 + wu)
          y1 = y_paper.call(v0)
          y2 = y_paper.call(v0 + hv)
          rx = [x1, x2].min
          ry = [y1, y2].min
          rw = (x2 - x1).abs
          rh = (y2 - y1).abs
          add_rect(doc, layer, page, rx, ry, rw, rh,
                   stroke_color: COLOR_CUTOUT_STROKE, stroke_width: 0.9, fill_color: COLOR_CUTOUT_FILL)
        when 'circle'
          cu = c['u_mm'].to_f
          cv = c['v_mm'].to_f
          r = c['radius_mm'].to_f
          next if r <= 0.1

          add_circle(doc, layer, page, x_paper.call(cu), y_paper.call(cv), r * scale,
                     stroke_color: COLOR_CUTOUT_STROKE, stroke_width: 0.9, fill_color: COLOR_CUTOUT_FILL)
        end
      end
    end

    def draw_horizontal_edge_strip(doc, layers, page, face_number:, code:, edge_mm:, sx:, sy:, sw:, sh:,
                                   span_mm:, t_mm:, scale:, base_w:, base_t:, flip_v:, band_on_outer:, holes:)
      bg = holes.empty? ? COLOR_WHITE : COLOR_STRIP_DRILLED_BG
      add_rect(doc, layers[:drawing], page, sx, sy, sw, sh,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: bg)

      # Centerline along thickness
      add_line(doc, layers[:drilling], page, sx, sy + sh / 2.0, sx + sw, sy + sh / 2.0,
               stroke_color: COLOR_GRID, stroke_width: 0.35, pattern: Layout::Style::STROKE_PATTERN_DASH)

      # Colored edge band bar on outer edge if banded
      if edge_mm && edge_mm.to_f > 0
        c = edge_color(edge_mm.to_f)
        bar_y = band_on_outer == :bottom ? (sy + sh - 1.6) : sy
        add_rect(doc, layers[:drawing], page, sx, bar_y, sw, 1.6,
                 stroke_color: c, stroke_width: 0.3, fill_color: c)
      end

      label = edge_mm && edge_mm.to_f > 0 ? "#{code} · кр. #{format_num(edge_mm)}" : code
      lbl_y = band_on_outer == :bottom ? (sy + sh - 2.6) : (sy + 2.6)
      add_anchored_text(doc, layers[:annot], page, label, sx + sw / 2.0, lbl_y,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER,
                        size: 6.0, bold: !holes.empty? || code.include?('[база]'), color: COLOR_MUTED, align: Layout::Style::ALIGN_CENTER)

      placed = []
      strip_hole_geoms = holes.map do |h|
        u_phys = base_w == 4 ? (span_mm - h['u_mm'].to_f) : h['u_mm'].to_f
        cx = sx + u_phys * scale
        v_phys = base_t == 5 ? (t_mm - h['v_mm'].to_f) : h['v_mm'].to_f
        v_frac = t_mm > 0 ? (v_phys / t_mm) : 0.5
        cy = flip_v ? (sy + sh * (1.0 - v_frac)) : (sy + sh * v_frac)
        dia = h['diameter_mm'].to_f
        r_paper = hole_paper_radius(dia, scale, max_r: sh * 0.34)
        { hole: h, cx: cx, cy: cy, dia: dia, r: r_paper }
      end

      strip_hole_geoms.each do |g|
        add_circle(doc, layers[:drilling], page, g[:cx], g[:cy], g[:r],
                   stroke_color: COLOR_EDGE_HOLE_STROKE, stroke_width: hole_stroke_width(g[:dia]),
                   fill_color: COLOR_EDGE_HOLE_FILL)
        if g[:dia] >= 14.0
          add_circle(doc, layers[:drilling], page, g[:cx], g[:cy], g[:r] * 0.55,
                     stroke_color: COLOR_EDGE_HOLE_STROKE, stroke_width: 0.45, fill_color: nil)
        end
        cross_arm = g[:r] + [0.40 + g[:r] * 0.08, 0.65].min
        draw_crosshair(doc, layers[:drilling], page, g[:cx], g[:cy], cross_arm, COLOR_EDGE_HOLE_STROKE)
        draw_hole_callout(doc, layers[:annot], page, g[:hole]['index'].to_s, g[:cx], g[:cy], g[:r],
                          COLOR_EDGE_HOLE_STROKE, placed,
                          all_holes: strip_hole_geoms, prefer_below: (band_on_outer == :top))
      end
    end

    def draw_vertical_edge_strip(doc, layers, page, face_number:, code:, edge_mm:, sx:, sy:, sw:, sh:,
                                 span_mm:, t_mm:, scale:, base_h:, base_t:, flip_v:, band_on_outer:, holes:)
      bg = holes.empty? ? COLOR_WHITE : COLOR_STRIP_DRILLED_BG
      add_rect(doc, layers[:drawing], page, sx, sy, sw, sh,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: bg)

      # Centerline along thickness
      add_line(doc, layers[:drilling], page, sx + sw / 2.0, sy, sx + sw / 2.0, sy + sh,
               stroke_color: COLOR_GRID, stroke_width: 0.35, pattern: Layout::Style::STROKE_PATTERN_DASH)

      # Colored edge band bar on outer edge if banded
      if edge_mm && edge_mm.to_f > 0
        c = edge_color(edge_mm.to_f)
        bar_x = band_on_outer == :left ? sx : (sx + sw - 1.6)
        add_rect(doc, layers[:drawing], page, bar_x, sy, 1.6, sh,
                 stroke_color: c, stroke_width: 0.3, fill_color: c)
      end

      label = edge_mm && edge_mm.to_f > 0 ? "#{code}\n(#{format_num(edge_mm)})" : code
      add_anchored_text(doc, layers[:annot], page, label, sx + sw / 2.0, sy + sh / 2.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER,
                        size: 5.8, bold: !holes.empty? || code.include?('[база]'), color: COLOR_MUTED, align: Layout::Style::ALIGN_CENTER)

      placed = []
      strip_hole_geoms = holes.map do |h|
        y_phys = base_h == 2 ? (span_mm - h['u_mm'].to_f) : h['u_mm'].to_f
        cy = sy + (span_mm - y_phys) * scale
        v_phys = base_t == 5 ? (t_mm - h['v_mm'].to_f) : h['v_mm'].to_f
        v_frac = t_mm > 0 ? (v_phys / t_mm) : 0.5
        cx = flip_v ? (sx + sw * (1.0 - v_frac)) : (sx + sw * v_frac)
        dia = h['diameter_mm'].to_f
        r_paper = hole_paper_radius(dia, scale, max_r: sw * 0.34)
        { hole: h, cx: cx, cy: cy, dia: dia, r: r_paper }
      end

      strip_hole_geoms.each do |g|
        add_circle(doc, layers[:drilling], page, g[:cx], g[:cy], g[:r],
                   stroke_color: COLOR_EDGE_HOLE_STROKE, stroke_width: hole_stroke_width(g[:dia]),
                   fill_color: COLOR_EDGE_HOLE_FILL)
        if g[:dia] >= 14.0
          add_circle(doc, layers[:drilling], page, g[:cx], g[:cy], g[:r] * 0.55,
                     stroke_color: COLOR_EDGE_HOLE_STROKE, stroke_width: 0.45, fill_color: nil)
        end
        cross_arm = g[:r] + [0.40 + g[:r] * 0.08, 0.65].min
        draw_crosshair(doc, layers[:drilling], page, g[:cx], g[:cy], cross_arm, COLOR_EDGE_HOLE_STROKE)
        draw_hole_callout(doc, layers[:annot], page, g[:hole]['index'].to_s, g[:cx], g[:cy], g[:r],
                          COLOR_EDGE_HOLE_STROKE, placed,
                          all_holes: strip_hole_geoms)
      end
    end

    def draw_coordinate_ticks(doc, layer, page, px, py, pw, ph, w_mm, h_mm, scale, base_w, base_h, holes)
      # Collect unique base-relative U (along width) and V (along height) coordinates
      us = []
      vs = []
      holes.each do |h|
        f = h['face_number']
        if f == 5 || f == 6
          us << h['u_mm'].to_f
          vs << h['v_mm'].to_f
        elsif f == 1 || f == 2
          us << h['u_mm'].to_f
        elsif f == 3 || f == 4
          vs << h['u_mm'].to_f
        end
      end

      # Draw non-overlapping U coordinate ticks along the top edge of the panel
      u_entries = us.uniq.map { |u| [base_w == 4 ? (px + (w_mm - u) * scale) : (px + u * scale), u] }.sort_by(&:first)
      last_x = -1e9
      u_entries.each do |tx, u|
        next if (tx - last_x) < 6.5

        add_line(doc, layer, page, tx, py, tx, py - 2.0, stroke_color: COLOR_DIM, stroke_width: 0.4)
        add_anchored_text(doc, layer, page, format_num(u), tx, py - 2.3,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_BOTTOM_CENTER,
                          size: 5.4, color: COLOR_DIM, align: Layout::Style::ALIGN_CENTER)
        last_x = tx
      end

      # Draw non-overlapping V coordinate ticks along the right edge of the panel
      v_entries = vs.uniq.map { |v| [base_h == 2 ? (py + v * scale) : (py + (h_mm - v) * scale), v] }.sort_by(&:first)
      last_y = -1e9
      v_entries.each do |ty, v|
        next if (ty - last_y) < 5.0

        add_line(doc, layer, page, px + pw, ty, px + pw + 2.0, ty, stroke_color: COLOR_DIM, stroke_width: 0.4)
        add_anchored_text(doc, layer, page, format_num(v), px + pw + 2.3, ty,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 5.4, color: COLOR_DIM)
        last_y = ty
      end
    end

    def draw_horizontal_dimension(doc, layer, page, x1, x2, dim_y, ext_start_y, label)
      add_line(doc, layer, page, x1, ext_start_y, x1, dim_y + 1.5, stroke_color: COLOR_DIM, stroke_width: 0.45)
      add_line(doc, layer, page, x2, ext_start_y, x2, dim_y + 1.5, stroke_color: COLOR_DIM, stroke_width: 0.45)
      add_line(doc, layer, page, x1, dim_y, x2, dim_y, stroke_color: COLOR_DIM, stroke_width: 0.55)
      # Architectural 45° tick marks
      add_line(doc, layer, page, x1 - 1.2, dim_y + 1.2, x1 + 1.2, dim_y - 1.2, stroke_color: COLOR_DIM, stroke_width: 0.8)
      add_line(doc, layer, page, x2 - 1.2, dim_y + 1.2, x2 + 1.2, dim_y - 1.2, stroke_color: COLOR_DIM, stroke_width: 0.8)
      add_anchored_text(doc, layer, page, label, (x1 + x2) / 2.0, dim_y - 1.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_BOTTOM_CENTER,
                        size: 7.5, bold: true, color: COLOR_INK, align: Layout::Style::ALIGN_CENTER)
    end

    def draw_vertical_dimension(doc, layer, page, y1, y2, dim_x, ext_start_x, label)
      add_line(doc, layer, page, ext_start_x, y1, dim_x - 1.5, y1, stroke_color: COLOR_DIM, stroke_width: 0.45)
      add_line(doc, layer, page, ext_start_x, y2, dim_x - 1.5, y2, stroke_color: COLOR_DIM, stroke_width: 0.45)
      add_line(doc, layer, page, dim_x, y1, dim_x, y2, stroke_color: COLOR_DIM, stroke_width: 0.55)
      add_line(doc, layer, page, dim_x - 1.2, y1 + 1.2, dim_x + 1.2, y1 - 1.2, stroke_color: COLOR_DIM, stroke_width: 0.8)
      add_line(doc, layer, page, dim_x - 1.2, y2 + 1.2, dim_x + 1.2, y2 - 1.2, stroke_color: COLOR_DIM, stroke_width: 0.8)
      add_anchored_text(doc, layer, page, label, dim_x - 1.2, (y1 + y2) / 2.0,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT,
                        size: 7.2, bold: true, color: COLOR_INK, align: Layout::Style::ALIGN_RIGHT)
    end

    def hole_paper_radius(dia_mm, scale, max_r: nil)
      d = [dia_mm.to_f, 1.0].max
      true_r = (d / 2.0) * scale

      # Monotonic visual radius floor (in mm on paper) so standard drill diameters
      # (Ø3, Ø5, Ø8, Ø10, Ø15, Ø35...) remain unmistakably distinct even at 1:6–1:12 scale.
      visual_r = if d <= 5.0
                   0.55 + (d / 5.0) * 0.30
                 elsif d <= 8.0
                   0.85 + ((d - 5.0) / 3.0) * 0.55
                 elsif d <= 15.0
                   1.40 + ((d - 8.0) / 7.0) * 0.85
                 elsif d <= 35.0
                   2.25 + ((d - 15.0) / 20.0) * 1.45
                 else
                   3.70 + (d - 35.0) * 0.05
                 end

      r = [true_r, visual_r].max
      max_r ? [r, max_r].min : r
    end

    def hole_stroke_width(dia_mm)
      d = dia_mm.to_f
      if d <= 6.0
        0.65
      elsif d <= 12.0
        0.85
      else
        1.05
      end
    end

    def draw_drill_diameter_legend(doc, layers, page, holes, scale, zx, zy, zw)
      diameters = holes.map { |h| h['diameter_mm'].to_f.round(2) }.select { |d| d > 0 }.uniq.sort
      return if diameters.empty?

      items = diameters.map do |d|
        r = hole_paper_radius(d, scale, max_r: 3.2)
        label = "Ø#{format_num(d)}"
        label_w = estimate_text_width_mm(label, 6.2)
        { dia: d, r: r, label: label, item_w: r * 2.0 + 1.4 + label_w }
      end

      prefix = 'Свёрла:'
      prefix_w = estimate_text_width_mm(prefix, 6.5) + 3.0
      gap_between = 3.5
      total_w = prefix_w + items.sum { |it| it[:item_w] } + gap_between * [items.length - 1, 0].max

      max_r = items.map { |it| it[:r] }.max || 1.0
      cy = zy + [3.5, max_r + 1.3].max
      cur_x = [zx + zw - 3.0 - total_w, zx + 74.0].max

      add_anchored_text(doc, layers[:annot], page, prefix, cur_x, cy,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 6.5, bold: true, color: COLOR_MUTED)
      cur_x += prefix_w

      items.each_with_index do |it, idx|
        cx = cur_x + it[:r]
        add_circle(doc, layers[:drilling], page, cx, cy, it[:r],
                   stroke_color: COLOR_DIM, stroke_width: hole_stroke_width(it[:dia]),
                   fill_color: COLOR_PANEL_BG)
        if it[:dia] >= 14.0
          add_circle(doc, layers[:drilling], page, cx, cy, it[:r] * 0.55,
                     stroke_color: COLOR_DIM, stroke_width: 0.45, fill_color: nil)
        end
        add_anchored_text(doc, layers[:annot], page, it[:label], cur_x + it[:r] * 2.0 + 0.5, cy,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: 6.2, bold: true, color: COLOR_INK)
        cur_x += it[:item_w] + (idx < items.length - 1 ? gap_between : 0.0)
      end
    end

    def draw_hole_callout(doc, layer, page, text, cx, cy, r_paper, color, placed_labels,
                          all_holes: [], bounds: nil, prefer_below: false)
      font_size = 5.5
      label_w = [estimate_text_width_mm(text, font_size), 1.3].max
      label_h = font_size * MM_PER_INCH / 72.0 * 0.85
      # LayOut's FormattedText adds ~0.75 mm of internal text-box margin around the anchor point,
      # so placing the anchor right next to the circle rim puts the glyphs cleanly ~0.85 mm outside.
      pad = 0.75
      gap = 0.10
      diag = r_paper * 0.72

      top_cand = [cx, cy - r_paper - gap, Layout::FormattedText::ANCHOR_TYPE_BOTTOM_CENTER, Layout::Style::ALIGN_CENTER]
      bot_cand = [cx, cy + r_paper + gap, Layout::FormattedText::ANCHOR_TYPE_TOP_CENTER, Layout::Style::ALIGN_CENTER]
      right_cand = [cx + r_paper + gap, cy, Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT, Layout::Style::ALIGN_LEFT]
      left_cand = [cx - r_paper - gap, cy, Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT, Layout::Style::ALIGN_RIGHT]

      candidates = if prefer_below
                     [bot_cand, top_cand, right_cand, left_cand]
                   else
                     [top_cand, bot_cand, right_cand, left_cand]
                   end
      candidates.concat([
        [cx + diag, cy - diag, Layout::FormattedText::ANCHOR_TYPE_BOTTOM_LEFT, Layout::Style::ALIGN_LEFT],
        [cx - diag, cy - diag, Layout::FormattedText::ANCHOR_TYPE_BOTTOM_RIGHT, Layout::Style::ALIGN_RIGHT],
        [cx + diag, cy + diag, Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT, Layout::Style::ALIGN_LEFT],
        [cx - diag, cy + diag, Layout::FormattedText::ANCHOR_TYPE_TOP_RIGHT, Layout::Style::ALIGN_RIGHT]
      ])

      best = nil
      best_score = Float::INFINITY

      candidates.each_with_index do |(lx, ly, anchor, align), idx|
        box = estimate_callout_box(lx, ly, anchor, label_w, label_h, pad)
        score = idx.to_f

        # Penalize overlapping any already-placed callout label
        placed_labels.each do |pb|
          if box[:x1] < pb[:x2] + 0.45 && box[:x2] > pb[:x1] - 0.45 &&
             box[:y1] < pb[:y2] + 0.40 && box[:y2] > pb[:y1] - 0.40
            score += 1000.0
          end
        end

        # Penalize overlapping any hole circle (other than clear margin outside own hole)
        all_holes.each do |hg|
          nearest_x = [[hg[:cx], box[:x1]].max, box[:x2]].min
          nearest_y = [[hg[:cy], box[:y1]].max, box[:y2]].min
          dist_sq = (hg[:cx] - nearest_x)**2 + (hg[:cy] - nearest_y)**2
          min_clear = hg[:r] + 0.45
          score += 500.0 if dist_sq < (min_clear * min_clear)
        end

        # Prefer keeping flat-face callouts inside the panel rectangle (away from edge ticks)
        if bounds
          if box[:x1] < bounds[:min_x] + 0.2 || box[:x2] > bounds[:max_x] - 0.2 ||
             box[:y1] < bounds[:min_y] + 0.2 || box[:y2] > bounds[:max_y] - 0.2
            score += 200.0
          end
        end

        if score < best_score
          best_score = score
          best = [lx, ly, anchor, align, box]
        end
      end

      lx, ly, anchor, align, box = best
      placed_labels << box
      add_anchored_text(doc, layer, page, text, lx, ly,
                        anchor: anchor, size: font_size, bold: true, color: color, align: align)
    end

    def estimate_callout_box(lx, ly, anchor, w, h, pad)
      case anchor
      when Layout::FormattedText::ANCHOR_TYPE_BOTTOM_CENTER
        { x1: lx - w / 2.0, x2: lx + w / 2.0, y1: ly - pad - h, y2: ly - pad }
      when Layout::FormattedText::ANCHOR_TYPE_TOP_CENTER
        { x1: lx - w / 2.0, x2: lx + w / 2.0, y1: ly + pad, y2: ly + pad + h }
      when Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT
        { x1: lx + pad, x2: lx + pad + w, y1: ly - h / 2.0, y2: ly + h / 2.0 }
      when Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT
        { x1: lx - pad - w, x2: lx - pad, y1: ly - h / 2.0, y2: ly + h / 2.0 }
      when Layout::FormattedText::ANCHOR_TYPE_BOTTOM_LEFT
        { x1: lx + pad, x2: lx + pad + w, y1: ly - pad - h, y2: ly - pad }
      when Layout::FormattedText::ANCHOR_TYPE_BOTTOM_RIGHT
        { x1: lx - pad - w, x2: lx - pad, y1: ly - pad - h, y2: ly - pad }
      when Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT
        { x1: lx + pad, x2: lx + pad + w, y1: ly + pad, y2: ly + pad + h }
      else # ANCHOR_TYPE_TOP_RIGHT
        { x1: lx - pad - w, x2: lx - pad, y1: ly + pad, y2: ly + pad + h }
      end
    end

    def holes_first_page_for(panel)
      card_h = panel_info_card_layout(panel, 1.0, PANEL_INFO_CARD_W_MM)[:height]
      holes_max_h = PANEL_RIGHT_COL_MAX_H_MM - card_h - PANEL_CARD_HOLES_GAP_MM
      max_rows = [((holes_max_h - 6.2 - 5.5) / 4.6).floor, 5].max
      [HOLES_ROWS_FIRST_PAGE, max_rows].min
    end

    def panel_info_card_layout(panel, scale_denom, w)
      usable_w = [w - 5.0, 20.0].max
      containers_raw = (panel['container_names'] || []).map { |n| n.to_s.strip }.reject(&:empty?).join(', ')
      containers_raw = '—' if containers_raw.empty?
      scale_str = scale_denom == scale_denom.to_i ? "1:#{scale_denom.to_i}" : "1:#{format_num(scale_denom)}"
      base_str = panel['base_summary'] || '3·В1, 1·Ш1, 6·Низ'
      edge_raw = panel['edge_summary'] || '—'

      entries = [
        { text: "Контейнер: #{containers_raw}", bold: false, color: COLOR_INK, wrap: true },
        { text: "Готовый: #{format_num(panel['width_mm'])} × #{format_num(panel['height_mm'])} × #{format_num(panel['thickness_mm'])} мм", bold: false, color: COLOR_INK, wrap: false },
        { text: "Распил: #{format_num(panel['cut_width_mm'])} × #{format_num(panel['cut_height_mm'])} мм  |  Масштаб #{scale_str}", bold: false, color: COLOR_INK, wrap: false },
        { text: "Кромка: #{edge_raw}", bold: false, color: COLOR_INK, wrap: true },
        { text: "База (0,0): #{base_str}", bold: false, color: COLOR_AXIS, wrap: false },
        { text: "Отверстий: #{(panel['holes'] || []).length} шт.  |  Вырезов: #{(panel['cutouts'] || []).length} шт.  |  Деталей: #{panel['quantity']} шт.", bold: true, color: COLOR_INK, wrap: false }
      ]

      display_lines = []
      rel_y = 9.5
      entries.each_with_index do |entry, entry_idx|
        rel_y += 4.4 if entry_idx > 0
        wrapped = entry[:wrap] ? wrap_text(entry[:text], usable_w, font_size_pt: PANEL_INFO_FONT_SIZE).split("\n") : [entry[:text]]
        wrapped.each_with_index do |line_text, line_idx|
          rel_y += 3.5 if line_idx > 0
          display_lines << { text: line_text, rel_y: rel_y, bold: entry[:bold], color: entry[:color] }
        end
      end

      height = [PANEL_INFO_CARD_MIN_H_MM, rel_y + 3.2].max
      { lines: display_lines, height: height }
    end

    def draw_panel_info_card(doc, layers, page, panel, scale_denom, x, y, w)
      layout = panel_info_card_layout(panel, scale_denom, w)
      h = layout[:height]

      add_rect(doc, layers[:drawing], page, x, y, w, h,
               stroke_color: COLOR_BORDER, stroke_width: 0.6, fill_color: COLOR_PANEL_BG)
      add_rect(doc, layers[:drawing], page, x, y, w, 6.5,
               stroke_color: COLOR_BORDER, stroke_width: 0.5, fill_color: COLOR_HEADER_BG)
      add_anchored_text(doc, layers[:annot], page, "Параметры детали #{panel['code']}", x + 2.5, y + 3.25,
                        anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                        size: 7.5, bold: true, color: COLOR_INK)

      layout[:lines].each do |line|
        add_anchored_text(doc, layers[:annot], page, line[:text], x + 2.5, y + line[:rel_y],
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT,
                          size: PANEL_INFO_FONT_SIZE, bold: line[:bold], color: line[:color])
      end

      h
    end

    def draw_holes_table(doc, layers, page, holes, x, y, w, max_h, empty_message:, truncated_note:)
      if holes.empty?
        return if empty_message.empty?

        add_rect(doc, layers[:drawing], page, x, y, w, 18.0,
                 stroke_color: COLOR_GRID, stroke_width: 0.5, fill_color: COLOR_PANEL_BG)
        add_anchored_text(doc, layers[:annot], page, empty_message, x + w / 2.0, y + 9.0,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER,
                          size: 8.0, color: COLOR_MUTED, align: Layout::Style::ALIGN_CENTER)
        return
      end

      headers = ['№', 'Грань', 'U, мм', 'V, мм', 'Ø×Гл.', 'Тип']
      base_widths = [8.5, 16.5, 14.5, 14.5, 18.5, 19.5]
      scale_w = w / base_widths.sum
      col_widths = base_widths.map { |cw| cw * scale_w }

      rows_count = holes.length + 1
      footer_space = truncated_note ? 5.5 : 0.0
      header_h = 6.2
      row_h = [5.1, (max_h - header_h - footer_space) / [holes.length, 1].max].min
      total_h = header_h + row_h * holes.length

      table = Layout::Table.new(bounds2d(x, y, w, total_h), rows_count, headers.length)
      col_widths.each_with_index { |cw, ci| table.get_column(ci).width = mm(cw) }
      table.get_row(0).height = mm(header_h)
      (1...rows_count).each { |ri| table.get_row(ri).height = mm(row_h) }

      apply_table_grid_styles(table, rows_count, headers.length)

      headers.each_with_index do |header, ci|
        set_table_cell(table, 0, ci, header, size: 6.4, bold: true, color: COLOR_INK,
                       align: Layout::Style::ALIGN_CENTER, bg_color: COLOR_TABLE_HEADER_BG)
      end

      holes.each_with_index do |hole, idx|
        row_idx = idx + 1
        bg = idx.odd? ? COLOR_PANEL_BG : COLOR_WHITE
        f_num = hole['face_number']
        face_str = "#{f_num}:#{hole['face_code']}"
        dia_str = "Ø#{format_num(hole['diameter_mm'])}×#{format_num(hole['depth_mm'])}"
        kind_str = HOLE_KIND_LABELS[hole['kind'].to_s] || hole['kind'].to_s
        face_color = case f_num
                     when 5 then COLOR_FACE5_STROKE
                     when 6 then COLOR_FACE6_STROKE
                     else COLOR_EDGE_HOLE_STROKE
                     end

        values = [
          hole['index'].to_s,
          face_str,
          format_num(hole['u_mm']),
          format_num(hole['v_mm']),
          dia_str,
          kind_str
        ]
        values.each_with_index do |val, ci|
          align = ci == 5 ? Layout::Style::ALIGN_LEFT : Layout::Style::ALIGN_CENTER
          color = (ci == 0 || ci == 1) ? face_color : COLOR_INK
          set_table_cell(table, row_idx, ci, val, size: 6.2, bold: (ci == 0), color: color,
                         align: align, bg_color: bg)
        end
      end

      doc.add_entity(table, layers[:annot], page)

      if truncated_note
        add_anchored_text(doc, layers[:annot], page, 'Продолжение таблицы отверстий см. на следующем листе →',
                          x + w, y + total_h + 3.2,
                          anchor: Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT,
                          size: 6.5, bold: true, color: COLOR_MUTED, align: Layout::Style::ALIGN_RIGHT)
      end
    end

    # --- Low-level LayOut Drawing Primitives -----------------------------------

    def draw_edge_band_stroke(doc, layer, page, edge_mm, x1, y1, x2, y2)
      return unless edge_mm && edge_mm.to_f > 0

      width_pt = edge_mm.to_f > 1.2 ? 2.4 : 1.7
      add_line(doc, layer, page, x1, y1, x2, y2,
               stroke_color: edge_color(edge_mm.to_f), stroke_width: width_pt)
    end

    def edge_color(thickness_mm)
      if thickness_mm <= 0.6
        COLOR_EDGE_THIN
      elsif thickness_mm <= 1.2
        COLOR_EDGE_MED
      else
        COLOR_EDGE_THICK
      end
    end

    def draw_crosshair(doc, layer, page, cx, cy, arm_mm, color)
      add_line(doc, layer, page, cx - arm_mm, cy, cx + arm_mm, cy, stroke_color: color, stroke_width: 0.35)
      add_line(doc, layer, page, cx, cy - arm_mm, cx, cy + arm_mm, stroke_color: color, stroke_width: 0.35)
    end

    def add_rect(doc, layer, page, x, y, w, h, stroke_color:, stroke_width:, fill_color:)
      rect = Layout::Rectangle.new(bounds2d(x, y, w, h))
      style = rect.style
      if stroke_color && stroke_width > 0
        style.stroked = true
        style.stroke_color = stroke_color
        style.stroke_width = stroke_width.to_f
      else
        style.stroked = false
      end
      if fill_color
        style.solid_filled = true
        style.fill_color = fill_color
      else
        style.solid_filled = false
      end
      rect.style = style
      doc.add_entity(rect, layer, page)
      rect
    end

    def add_circle(doc, layer, page, cx, cy, r_mm, stroke_color:, stroke_width:, fill_color:,
                   pattern: Layout::Style::STROKE_PATTERN_SOLID)
      ellipse = Layout::Ellipse.new(bounds2d(cx - r_mm, cy - r_mm, r_mm * 2.0, r_mm * 2.0))
      style = ellipse.style
      if stroke_color && stroke_width > 0
        style.stroked = true
        style.stroke_color = stroke_color
        style.stroke_width = stroke_width.to_f
        style.stroke_pattern = pattern
      else
        style.stroked = false
      end
      if fill_color
        style.solid_filled = true
        style.fill_color = fill_color
      else
        style.solid_filled = false
      end
      ellipse.style = style
      doc.add_entity(ellipse, layer, page)
      ellipse
    end

    def add_line(doc, layer, page, x1, y1, x2, y2, stroke_color:, stroke_width:,
                 pattern: Layout::Style::STROKE_PATTERN_SOLID)
      return if (x1 - x2).abs < 0.01 && (y1 - y2).abs < 0.01

      path = Layout::Path.new(pt2d(x1, y1), pt2d(x2, y2))
      style = path.style
      style.stroked = true
      style.solid_filled = false
      style.stroke_color = stroke_color
      style.stroke_width = stroke_width.to_f
      style.stroke_pattern = pattern
      path.style = style
      doc.add_entity(path, layer, page)
      path
    end

    def add_anchored_text(doc, layer, page, text, x, y, anchor:, size: 8.0, bold: false,
                          color: COLOR_INK, align: Layout::Style::ALIGN_LEFT)
      ft = Layout::FormattedText.new(text.to_s, pt2d(x, y), anchor)
      style = ft.style
      style.font_family = FONT_FAMILY
      style.font_size = size.to_f
      style.text_bold = !!bold
      style.text_color = color
      style.text_alignment = align
      style.stroked = false
      style.solid_filled = false
      ft.style = style
      doc.add_entity(ft, layer, page)
      ft
    end

    def apply_table_grid_styles(table, rows_count, cols_count)
      thin_style = Layout::Style.new
      thin_style.stroked = true
      thin_style.stroke_color = COLOR_GRID
      thin_style.stroke_width = 0.45

      header_border = Layout::Style.new
      header_border.stroked = true
      header_border.stroke_color = COLOR_INK
      header_border.stroke_width = 0.75

      (0...rows_count).each do |ri|
        row = table.get_row(ri)
        row.top_edge_style = (ri == 0 ? header_border : thin_style)
        row.bottom_edge_style = (ri == 0 || ri == rows_count - 1 ? header_border : thin_style)
      end

      (0...cols_count).each do |ci|
        col = table.get_column(ci)
        col.left_edge_style = (ci == 0 ? header_border : thin_style)
        col.right_edge_style = (ci == cols_count - 1 ? header_border : thin_style)
      end
    rescue StandardError => error
      puts "SketchUp Link LayOut table grid style warning: #{error.message}"
    end

    def set_table_cell(table, row_idx, col_idx, text, size:, bold:, color:, align:, bg_color:)
      ft = Layout::FormattedText.new(text.to_s, Geom::Point2d.new(0, 0), Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT)
      style = ft.style
      style.font_family = FONT_FAMILY
      style.font_size = size.to_f
      style.text_bold = !!bold
      style.text_color = color
      style.text_alignment = align
      begin
        if style.respond_to?(:text_anchor=) && defined?(Layout::Style::ANCHOR_CENTER)
          style.text_anchor = Layout::Style::ANCHOR_CENTER
        end
      rescue StandardError
        # Keep default vertical alignment if unsupported
      end
      if bg_color
        style.solid_filled = true
        style.fill_color = bg_color
      end
      ft.style = style
      table[row_idx, col_idx].data = ft
    end

    def format_container_names_multiline(container_names, max_width_mm, font_size_pt:)
      names = (container_names || []).map { |n| n.to_s.strip }.reject(&:empty?)
      return '—' if names.empty?

      joined = names.join(', ')
      if names.length > 1 && estimate_text_width_mm(joined, font_size_pt) > max_width_mm
        names.map { |name| wrap_text(name, max_width_mm, font_size_pt: font_size_pt) }.join("\n")
      else
        wrap_text(joined, max_width_mm, font_size_pt: font_size_pt)
      end
    end

    def wrap_text(str, max_width_mm, font_size_pt:)
      text = str.to_s
      return '' if text.empty?
      return text if max_width_mm <= 0

      text.split("\n", -1).map { |para| wrap_paragraph(para, max_width_mm, font_size_pt) }.join("\n")
    end

    def wrap_paragraph(para, max_width_mm, font_size_pt)
      stripped = para.strip
      return '' if stripped.empty?
      return stripped if estimate_text_width_mm(stripped, font_size_pt) <= max_width_mm

      words = stripped.split(/[ \t]+/)
      lines = []
      current = ''

      words.each do |word|
        if current.empty?
          if estimate_text_width_mm(word, font_size_pt) <= max_width_mm
            current = word
          else
            pieces = break_long_word(word, max_width_mm, font_size_pt)
            lines.concat(pieces[0...-1])
            current = pieces.last.to_s
          end
        else
          candidate = "#{current} #{word}"
          if estimate_text_width_mm(candidate, font_size_pt) <= max_width_mm
            current = candidate
          else
            lines << current
            if estimate_text_width_mm(word, font_size_pt) <= max_width_mm
              current = word
            else
              pieces = break_long_word(word, max_width_mm, font_size_pt)
              lines.concat(pieces[0...-1])
              current = pieces.last.to_s
            end
          end
        end
      end

      lines << current unless current.empty?
      lines.join("\n")
    end

    def break_long_word(word, max_width_mm, font_size_pt)
      chars = word.chars
      pieces = []
      start_idx = 0

      while start_idx < chars.length
        cur_w = 0.0
        end_idx = start_idx
        last_soft_break = nil

        while end_idx < chars.length
          ch = chars[end_idx]
          ch_w = char_width_mm(ch, font_size_pt)
          break if end_idx > start_idx && (cur_w + ch_w) > max_width_mm

          cur_w += ch_w
          end_idx += 1
          if (ch == '/' || ch == '\\' || ch == '-' || ch == '_' || ch == ',' || ch == ';' || ch == ':') &&
             (end_idx - start_idx) >= 3
            last_soft_break = end_idx
          end
        end

        split_at = if end_idx < chars.length && last_soft_break && (last_soft_break - start_idx) >= ((end_idx - start_idx) / 2)
                     last_soft_break
                   else
                     end_idx
                   end
        pieces << chars[start_idx...split_at].join
        start_idx = split_at
      end

      pieces
    end

    def estimate_text_width_mm(text, font_size_pt)
      total = 0.0
      text.to_s.each_char { |ch| total += char_width_mm(ch, font_size_pt) }
      total
    end

    def char_width_mm(ch, font_size_pt)
      em_mm = font_size_pt.to_f * MM_PER_INCH / 72.0
      factor = case ch
               when ' ', '.', ',', ':', ';', '!', 'i', 'l', 'I', 'j', 't', 'f', 'r', '(', ')', '[', ']', '/', '\\', '|', '-', '·'
                 0.34
               when 'W', 'M', 'Ж', 'Ш', 'Щ', 'Ю', 'Ы', 'М', 'Ф', 'Д', 'ж', 'ш', 'щ', 'ю', 'ы', 'м', 'ф', 'm', 'w', '—', '…'
                 0.82
               when 'A'..'Z', 'А'..'Я', 'Ё'
                 0.70
               else
                 0.56
               end
      em_mm * factor
    end

    def format_num(value)
      f = value.to_f.round(2)
      if (f - f.round).abs < 0.005
        f.round.to_s
      else
        format('%.2f', f).sub(/0+\z/, '').sub(/\.\z/, '').tr('.', ',')
      end
    end

    def truncate(str, max_len)
      return '' if str.nil?
      return str if max_len < 4 || str.length <= max_len

      "#{str[0, max_len - 1]}…"
    end
  end
end
