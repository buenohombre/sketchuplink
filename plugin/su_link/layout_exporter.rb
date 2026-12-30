require 'fileutils'
require 'securerandom'
require 'tmpdir'

module SketchupLink
  # Thin SketchUp LayOut (.layout) renderer.
  # All business calculations (procurement, cutting optimization, pagination, text wrapping,
  # scales, and 2D coordinates) live in C# (LayoutDocumentComposer). This class only:
  #   1. Captures an isolated 3D .skp snapshot from the active SketchUp model.
  #   2. Replays the declarative JSON pages/entities into a native Layout::Document.
  #   3. Saves the .layout file to output_path.
  class LayoutExporter
    MM_PER_INCH = 25.4
    DEFAULT_PAGE_W_MM = 297.0
    DEFAULT_PAGE_H_MM = 210.0
    DEFAULT_FONT_FAMILY = 'Arial'.freeze

    COLOR_INK = Sketchup::Color.new(15, 23, 42)
    COLOR_GRID = Sketchup::Color.new(203, 213, 225)
    COLOR_MUTED = Sketchup::Color.new(71, 85, 105)

    def initialize(document, model: Sketchup.active_model)
      @document = document
      @model = model
      @font_family = (@document[:font_family] || DEFAULT_FONT_FAMILY).to_s
      @color_cache = {}
      @has_3d_view = false
      @view_3d_warning = nil
    end

    # Builds the .layout file at output_path and returns metadata hash.
    def export(output_path)
      raise 'LayOut Ruby API is unavailable in this SketchUp edition.' unless defined?(Layout::Document)

      pages_spec = @document[:pages] || []
      raise ArgumentError, 'document.pages must be a non-empty JSON array.' if pages_spec.empty?

      FileUtils.mkdir_p(File.dirname(output_path))
      tmp_skp = capture_model_snapshot

      begin
        doc = Layout::Document.new
        configure_document(doc)
        layers = setup_layers(doc)

        pages_spec.each_with_index do |page_spec, idx|
          page = if idx == 0
                   p = doc.pages.first
                   p.name = page_spec[:name].to_s
                   p
                 else
                   doc.pages.add(page_spec[:name].to_s)
                 end

          (page_spec[:entities] || []).each do |entity|
            render_entity(doc, layers, page, entity, tmp_skp)
          end
        end

        doc.save(output_path)
        result = {
          file_path: output_path,
          page_count: doc.pages.length,
          size_bytes: File.size(output_path),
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
      page_info.width = mm(@document[:page_width_mm] || DEFAULT_PAGE_W_MM)
      page_info.height = mm(@document[:page_height_mm] || DEFAULT_PAGE_H_MM)
      page_info.display_resolution = Layout::PageInfo::RESOLUTION_HIGH if page_info.respond_to?(:display_resolution=)
      page_info.output_resolution = Layout::PageInfo::RESOLUTION_HIGH if page_info.respond_to?(:output_resolution=)
    end

    def setup_layers(doc)
      layers = {}
      layer_specs = @document[:layers] || []
      layer_specs.each do |entry|
        key = entry[:key].to_s
        name = entry[:name].to_s
        next if key.empty? || name.empty?

        layers[key.to_sym] = doc.layers.add(name)
      end
      layers[:default] ||= layers.values.first || doc.layers.add('Чертёж')
      layers
    end

    def resolve_layer(layers, key)
      layers[key.to_s.to_sym] || layers[:default]
    end

    # --- 3D Snapshot from Active SketchUp Model --------------------------------

    def capture_model_snapshot
      unless @model && @model.entities.length > 0
        @view_3d_warning = 'Active SketchUp model has no entities.'
        return nil
      end

      target_groups = collect_snapshot_groups
      if target_groups.empty?
        @view_3d_warning = "Project #{@document[:project_id]} is not loaded in the active SketchUp model."
        return nil
      end

      tmp_path = File.join(Dir.tmpdir, "sketchuplink_3d_#{SecureRandom.hex(6)}.skp")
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

    def collect_snapshot_groups
      registry = SketchupLink.object_registry
      panel_ids = (@document[:panel_ids] || []).uniq

      panel_entries = []
      panel_ids.each do |pid|
        obj = registry.find(pid)
        next unless obj.is_a?(Panel)

        grp = obj.entity(@model)
        next unless grp && grp.valid?

        panel_entries << [grp, obj.world_transformation(@model)]
      end
      return panel_entries unless panel_entries.empty?

      project_id = @document[:project_id]
      active_id = ProjectSync.active_project_id(@model)
      return [] unless project_id && !project_id.empty?

      registry.root_containers.each_with_object([]) do |container, acc|
        next unless (container.project_id || active_id) == project_id

        grp = container.entity(@model)
        next unless grp && grp.valid?

        acc << [grp, grp.transformation]
      end
    end

    # --- Primitive Dispatcher --------------------------------------------------

    def render_entity(doc, layers, page, entity, tmp_skp)
      layer = resolve_layer(layers, entity[:layer])
      case entity[:kind]
      when 'rect'
        render_rect(doc, layer, page, entity)
      when 'line'
        render_line(doc, layer, page, entity)
      when 'circle'
        render_circle(doc, layer, page, entity)
      when 'text'
        render_text(doc, layer, page, entity)
      when 'table'
        render_table(doc, layer, page, entity)
      when 'viewport_3d'
        render_viewport_3d(doc, layers, layer, page, entity, tmp_skp)
      end
    end

    def render_rect(doc, layer, page, e)
      rect = Layout::Rectangle.new(bounds2d(e[:x], e[:y], e[:w], e[:h]))
      style = rect.style
      stroke_color = parse_color(e[:stroke])
      stroke_w = e[:stroke_w].to_f
      if stroke_color && stroke_w > 0
        style.stroked = true
        style.stroke_color = stroke_color
        style.stroke_width = stroke_w
        style.stroke_pattern = parse_pattern(e[:pattern])
      else
        style.stroked = false
      end

      fill_color = parse_color(e[:fill])
      if fill_color
        style.solid_filled = true
        style.fill_color = fill_color
      else
        style.solid_filled = false
      end
      rect.style = style
      doc.add_entity(rect, layer, page)
    end

    def render_line(doc, layer, page, e)
      x1 = e[:x1].to_f
      y1 = e[:y1].to_f
      x2 = e[:x2].to_f
      y2 = e[:y2].to_f
      return if (x1 - x2).abs < 0.01 && (y1 - y2).abs < 0.01

      path = Layout::Path.new(pt2d(x1, y1), pt2d(x2, y2))
      style = path.style
      style.stroked = true
      style.solid_filled = false
      style.stroke_color = parse_color(e[:stroke]) || COLOR_INK
      style.stroke_width = e[:stroke_w].to_f
      style.stroke_pattern = parse_pattern(e[:pattern])
      path.style = style
      doc.add_entity(path, layer, page)
    end

    def render_circle(doc, layer, page, e)
      cx = e[:cx].to_f
      cy = e[:cy].to_f
      r = e[:r].to_f
      ellipse = Layout::Ellipse.new(bounds2d(cx - r, cy - r, r * 2.0, r * 2.0))
      style = ellipse.style
      stroke_color = parse_color(e[:stroke])
      stroke_w = e[:stroke_w].to_f
      if stroke_color && stroke_w > 0
        style.stroked = true
        style.stroke_color = stroke_color
        style.stroke_width = stroke_w
        style.stroke_pattern = parse_pattern(e[:pattern])
      else
        style.stroked = false
      end

      fill_color = parse_color(e[:fill])
      if fill_color
        style.solid_filled = true
        style.fill_color = fill_color
      else
        style.solid_filled = false
      end
      ellipse.style = style
      doc.add_entity(ellipse, layer, page)
    end

    def render_text(doc, layer, page, e)
      ft = Layout::FormattedText.new(e[:text].to_s, pt2d(e[:x], e[:y]), parse_anchor(e[:anchor]))
      style = ft.style
      style.font_family = @font_family
      style.font_size = (e[:size] || 8.0).to_f
      style.text_bold = !!e[:bold]
      style.text_color = parse_color(e[:color]) || COLOR_INK
      style.text_alignment = parse_align(e[:align])
      style.stroked = false
      style.solid_filled = false
      ft.style = style
      doc.add_entity(ft, layer, page)
    end

    def render_table(doc, layer, page, e)
      col_widths = e[:col_widths] || []
      row_heights = e[:row_heights] || []
      cells = e[:cells] || []
      rows_count = row_heights.length
      cols_count = col_widths.length
      return if rows_count <= 0 || cols_count <= 0

      table = Layout::Table.new(bounds2d(e[:x], e[:y], e[:w], e[:h]), rows_count, cols_count)
      col_widths.each_with_index { |cw, ci| table.get_column(ci).width = mm(cw) }
      row_heights.each_with_index { |rh, ri| table.get_row(ri).height = mm(rh) }

      apply_table_grid_styles(table, rows_count, cols_count)

      cells.each_with_index do |row_cells, ri|
        next if ri >= rows_count

        row_cells.each_with_index do |cell, ci|
          next if ci >= cols_count

          set_table_cell(table, ri, ci, cell)
        end
      end

      # Re-apply minimum row heights after inserting text (LayOut may shrink empty rows).
      row_heights.each_with_index do |rh, ri|
        row_obj = table.get_row(ri)
        target_h = mm(rh)
        row_obj.height = target_h if ri == 0 || row_obj.height < target_h
      end

      doc.add_entity(table, layer, page)
    end

    def render_viewport_3d(doc, layers, layer, page, e, tmp_skp)
      x = e[:x].to_f
      y = e[:y].to_f
      w = e[:w].to_f
      h = e[:h].to_f

      if tmp_skp && File.exist?(tmp_skp)
        begin
          vp_bounds = bounds2d(x, y, w, h)
          skp_model = Layout::SketchUpModel.new(tmp_skp, vp_bounds)
          doc.add_entity(skp_model, layer, page)
          begin
            skp_model.render_mode = Layout::SketchUpModel::VECTOR_RENDER
          rescue StandardError
            skp_model.render_mode = Layout::SketchUpModel::HYBRID_RENDER rescue nil
          end
          skp_model.perspective = false rescue nil
          skp_model.view = Layout::SketchUpModel::ISO_VIEW rescue nil
          skp_model.display_background = false rescue nil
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

      fallback = e[:fallback_text].to_s
      return if fallback.empty?

      fb_layer = resolve_layer(layers, e[:fallback_layer] || 'annot')
      ft = Layout::FormattedText.new(fallback, pt2d(x + w / 2.0, y + h / 2.0), Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER)
      style = ft.style
      style.font_family = @font_family
      style.font_size = 8.0
      style.text_bold = false
      style.text_color = COLOR_MUTED
      style.text_alignment = Layout::Style::ALIGN_CENTER
      style.stroked = false
      style.solid_filled = false
      ft.style = style
      doc.add_entity(ft, fb_layer, page)
    end

    def fit_3d_viewport_to_bounds(skp_model, vp_bounds)
      return unless @snapshot_corners && @snapshot_corners.length == 8
      return unless skp_model.respond_to?(:model_to_paper_point)

      pts = @snapshot_corners.map { |c| skp_model.model_to_paper_point(c) }.compact
      return if pts.empty?

      xs = pts.map(&:x)
      ys = pts.map(&:y)
      cur_w = xs.max - xs.min
      cur_h = ys.max - ys.min
      return if cur_w <= 1e-4 || cur_h <= 1e-4

      vx = vp_bounds.upper_left.x
      vy = vp_bounds.upper_left.y
      vw = vp_bounds.width
      vh = vp_bounds.height

      fill_ratio = 0.72
      k = [(vw * fill_ratio) / cur_w, (vh * fill_ratio) / cur_h].min
      k = [[k, 0.25].max, 15.0].min

      skp_model.preserve_scale_on_resize = false if skp_model.respond_to?(:preserve_scale_on_resize=)
      skp_model.transform!(Geom::Transformation2d.scaling(k))
      skp_model.render if skp_model.render_needed?

      pts2 = @snapshot_corners.map { |c| skp_model.model_to_paper_point(c) }.compact
      unless pts2.empty?
        xs2 = pts2.map(&:x)
        ys2 = pts2.map(&:y)
        dx = (vx + vw / 2.0) - (xs2.min + xs2.max) / 2.0
        dy = (vy + vh / 2.0) - (ys2.min + ys2.max) / 2.0
        skp_model.transform!(Geom::Transformation2d.translation(Geom::Vector2d.new(dx, dy)))
      end

      skp_model.clip_mask = Layout::Rectangle.new(vp_bounds) if skp_model.respond_to?(:clip_mask=)
    rescue StandardError => error
      @view_3d_warning = "3D viewport auto-fit warning: #{error.class}: #{error.message}"
      puts "SketchUp Link LayOut #{@view_3d_warning}"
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

    def set_table_cell(table, row_idx, col_idx, cell)
      ft = Layout::FormattedText.new(cell[:text].to_s, Geom::Point2d.new(0, 0), Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT)
      style = ft.style
      style.font_family = @font_family
      style.font_size = (cell[:size] || 7.0).to_f
      style.text_bold = !!cell[:bold]
      style.text_color = parse_color(cell[:color]) || COLOR_INK
      style.text_alignment = parse_align(cell[:align])
      begin
        if style.respond_to?(:text_anchor=) && defined?(Layout::Style::ANCHOR_CENTER)
          style.text_anchor = Layout::Style::ANCHOR_CENTER
        end
      rescue StandardError
        # Keep default vertical alignment if unsupported
      end
      bg_color = parse_color(cell[:bg])
      if bg_color
        style.solid_filled = true
        style.fill_color = bg_color
      end
      ft.style = style
      table[row_idx, col_idx].data = ft
    end

    # --- Style Parsers ---------------------------------------------------------

    def parse_color(hex)
      return nil if hex.nil? || hex.to_s.empty?

      @color_cache[hex] ||= begin
        str = hex.to_s.strip
        if str =~ /\A#([0-9a-fA-F]{2})([0-9a-fA-F]{2})([0-9a-fA-F]{2})\z/
          Sketchup::Color.new(Regexp.last_match(1).to_i(16), Regexp.last_match(2).to_i(16), Regexp.last_match(3).to_i(16))
        end
      end
    end

    def parse_pattern(name)
      name == 'dash' ? Layout::Style::STROKE_PATTERN_DASH : Layout::Style::STROKE_PATTERN_SOLID
    end

    def parse_align(name)
      case name
      when 'center' then Layout::Style::ALIGN_CENTER
      when 'right' then Layout::Style::ALIGN_RIGHT
      else Layout::Style::ALIGN_LEFT
      end
    end

    def parse_anchor(name)
      case name
      when 'top_left' then Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT
      when 'top_center' then Layout::FormattedText::ANCHOR_TYPE_TOP_CENTER
      when 'top_right' then Layout::FormattedText::ANCHOR_TYPE_TOP_RIGHT
      when 'center_left' then Layout::FormattedText::ANCHOR_TYPE_CENTER_LEFT
      when 'center_center' then Layout::FormattedText::ANCHOR_TYPE_CENTER_CENTER
      when 'center_right' then Layout::FormattedText::ANCHOR_TYPE_CENTER_RIGHT
      when 'bottom_left' then Layout::FormattedText::ANCHOR_TYPE_BOTTOM_LEFT
      when 'bottom_center' then Layout::FormattedText::ANCHOR_TYPE_BOTTOM_CENTER
      when 'bottom_right' then Layout::FormattedText::ANCHOR_TYPE_BOTTOM_RIGHT
      else Layout::FormattedText::ANCHOR_TYPE_TOP_LEFT
      end
    end
  end
end
